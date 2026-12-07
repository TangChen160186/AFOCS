using System.ComponentModel.Composition;
using System.Net.Sockets;
using System.Text;
using Serilog;

namespace AFOCS.Communication;

[Export(typeof(ITcpClient))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[method: ImportingConstructor]
public class TcpClient(ILogger logger) : ITcpClient, IDisposable
{
    private System.Net.Sockets.TcpClient? _tcpClient;
    private NetworkStream? _networkStream;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Thread? _readThread;
    private Thread? _reconnectThread;
    private volatile bool _disposed;
    private volatile bool _isManualDisconnect;
    private volatile bool _connectionLost;
    private readonly Encoding _encoding = Encoding.ASCII;

    private readonly StringBuilder _receiveBuffer = new();
    private readonly object _bufferLock = new();
    private string? _currentTerminator;
    private string? _responseText;
    private ManualResetEventSlim? _responseSignal;

    private TcpClientConfig? _config;
    private int _reconnectAttempts;

    public bool IsConnected => _tcpClient?.Connected ?? false;
    public string RemoteEndPoint => _tcpClient?.Client?.RemoteEndPoint?.ToString() ?? "Not Connected";
    public string WriteLineEnding { get; private set; } = "\r\n";
    public string ReadLineEnding { get; private set; } = "\r\n";

    public event EventHandler<string>? DataReceived;
    public event EventHandler<Exception>? ErrorOccurred;
    public event EventHandler? Disconnected;
    public event EventHandler? Connected;
    public event EventHandler<int>? Reconnecting;

    public Task<bool> ConnectAsync(TcpClientConfig config, CancellationToken cancellationToken = default)
        => Task.Run(() => ConnectCore(config), cancellationToken);

    private bool ConnectCore(TcpClientConfig config)
    {
        _lock.Wait();
        try
        {
            if (IsConnected)
            {
                logger?.Warning("TCP 客户端已连接，请先断开当前连接");
                return false;
            }

            _config = config;
            _isManualDisconnect = false;
            _connectionLost = false;
            WriteLineEnding = config.WriteLineEnding;
            ReadLineEnding = config.ReadLineEnding;

            _tcpClient = new System.Net.Sockets.TcpClient
            {
                ReceiveBufferSize = config.ReceiveBufferSize,
                SendTimeout = config.WriteTimeout,
                // 同步阻塞读取需要无限接收超时，否则空闲超过 ReadTimeout 会误判为断线
                ReceiveTimeout = 0,
                NoDelay = true,
                LingerState = new LingerOption(true, 0)
            };

            using var connectCts = new CancellationTokenSource(config.ConnectTimeout);
            try
            {
                _tcpClient.ConnectAsync(config.IpAddress, config.Port, connectCts.Token)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();
            }
            catch (OperationCanceledException)
            {
                _tcpClient.Close();
                _tcpClient.Dispose();
                _tcpClient = null;

                logger.Error($"连接 {config.IpAddress}:{config.Port} 超时");
                throw new TimeoutException($"连接超时 ({config.ConnectTimeout}ms)");
            }

            _networkStream = _tcpClient.GetStream();

            lock (_bufferLock)
            {
                _receiveBuffer.Clear();
            }

            _readThread = new Thread(ReadLoop) { IsBackground = true, Name = "TcpClient.ReadLoop" };
            _readThread.Start();

            logger.Information($"已连接到 {config.IpAddress}:{config.Port}");
            Connected?.Invoke(this, EventArgs.Empty);

            return true;
        }
        catch (Exception ex)
        {
            logger.Error(ex, $"连接 {config.IpAddress}:{config.Port} 失败，{ex.Message}");
            ErrorOccurred?.Invoke(this, ex);

            CleanupConnection();
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task DisconnectAsync()
        => Task.Run(DisconnectCore);

    private void DisconnectCore()
    {
        _lock.Wait();
        try
        {
            bool wasConnected = IsConnected;

            _isManualDisconnect = true;
            _connectionLost = true;

            StopBackgroundThreads();

            lock (_bufferLock)
            {
                // 解除正在等待响应的调用方，避免手动断开后 SendAndReceive 永久挂起
                _responseSignal?.Set();
                _responseSignal = null;
                _currentTerminator = null;
                _responseText = null;
                _receiveBuffer.Clear();
            }

            if (wasConnected)
            {
                logger?.Information("TCP 连接已断开");
                Disconnected?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            logger?.Error(ex, "断开连接时发生错误");
            ErrorOccurred?.Invoke(this, ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>关闭连接并停止后台读线程、重连线程。</summary>
    private void StopBackgroundThreads()
    {
        // 先关闭流以解除读线程的阻塞读取
        CleanupConnection();

        var readThread = _readThread;
        _readThread = null;
        if (readThread != null && readThread != Thread.CurrentThread && !readThread.Join(2000))
        {
            logger?.Warning("读线程未能及时退出");
        }

        var reconnectThread = _reconnectThread;
        _reconnectThread = null;
        if (reconnectThread != null && reconnectThread != Thread.CurrentThread && !reconnectThread.Join(1000))
        {
            logger?.Warning("重连线程未能及时退出");
        }
    }

    private void CleanupConnection()
    {
        _networkStream?.Close();
        _networkStream?.Dispose();
        _networkStream = null;

        _tcpClient?.Close();
        _tcpClient?.Dispose();
        _tcpClient = null;
    }

    private void ReadLoop()
    {
        try
        {
            var buffer = new byte[4096];
            while (!_disposed && !_isManualDisconnect && _networkStream != null)
            {
                try
                {
                    int bytesRead = _networkStream.Read(buffer, 0, buffer.Length);

                    if (bytesRead == 0)
                    {
                        logger?.Warning("连接已关闭（接收到 0 字节）");
                        HandleDisconnection();
                        break;
                    }

                    var receivedText = _encoding.GetString(buffer, 0, bytesRead);

                    lock (_bufferLock)
                    {
                        _receiveBuffer.Append(receivedText);

                        if (_responseSignal != null && _currentTerminator != null)
                        {
                            var terminatorIndex = _receiveBuffer.ToString().IndexOf(_currentTerminator, StringComparison.Ordinal);
                            if (terminatorIndex >= 0)
                            {
                                _responseText = _receiveBuffer.ToString(0, terminatorIndex);
                                _receiveBuffer.Remove(0, terminatorIndex + _currentTerminator.Length);
                                _responseSignal.Set();
                            }
                        }
                    }

                    logger?.Verbose($"接收到数据: {bytesRead} 字节 - {EscapeText(receivedText)}");
                    DataReceived?.Invoke(this, receivedText);
                }
                catch (IOException ex)
                {
                    if (_disposed || _isManualDisconnect) break;
                    logger?.Warning(ex, "网络流读取异常，连接可能已断开");
                    HandleDisconnection();
                    break;
                }
                catch (SocketException ex)
                {
                    if (_disposed || _isManualDisconnect) break;
                    logger?.Error(ex, "Socket 异常");
                    HandleDisconnection();
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_disposed) break;
                    logger?.Error(ex, "读取数据时发生错误");
                    ErrorOccurred?.Invoke(this, ex);
                    Thread.Sleep(100);
                }
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                logger?.Error(ex, "连续读取线程发生严重错误");
                ErrorOccurred?.Invoke(this, ex);
            }
        }
    }

    private void HandleDisconnection()
    {
        if (_isManualDisconnect) return;

        lock (_bufferLock)
        {
            _receiveBuffer.Clear();
            _responseText = null;
            _currentTerminator = null;
        }

        _connectionLost = true;
        _responseSignal?.Set();

        CleanupConnection();

        Disconnected?.Invoke(this, EventArgs.Empty);

        if (_config?.AutoReconnect == true && !_isManualDisconnect)
        {
            _reconnectAttempts = 0;
            _reconnectThread = new Thread(AutoReconnectLoop) { IsBackground = true, Name = "TcpClient.ReconnectLoop" };
            _reconnectThread.Start();
        }
    }

    private void AutoReconnectLoop()
    {
        while (_config?.AutoReconnect == true && !_isManualDisconnect && !_disposed)
        {
            if (_reconnectAttempts >= _config!.MaxReconnectAttempts)
            {
                logger?.Error($"自动重连失败，已达到最大尝试次数 ({_config.MaxReconnectAttempts})");
                ErrorOccurred?.Invoke(this, new Exception($"自动重连失败，已尝试 {_reconnectAttempts} 次"));
                break;
            }

            _reconnectAttempts++;
            Reconnecting?.Invoke(this, _reconnectAttempts);

            logger?.Information($"尝试自动重连 (第 {_reconnectAttempts} 次)...");

            Thread.Sleep(_config!.ReconnectInterval);

            if (_isManualDisconnect || _disposed) break;

            try
            {
                if (ConnectCore(_config))
                {
                    logger?.Information("自动重连成功");
                    return;
                }
            }
            catch (Exception ex)
            {
                logger?.Warning(ex, $"自动重连失败 (第 {_reconnectAttempts} 次)");
            }
        }
    }

    public Task<int> SendWithoutResponseAsync(string text, CancellationToken cancellationToken = default)
        => Task.Run(() => SendWithoutResponseCore(text), cancellationToken);

    private int SendWithoutResponseCore(string text)
    {
        if (!IsConnected || _networkStream == null)
        {
            throw new InvalidOperationException("TCP 客户端未连接");
        }

        _lock.Wait();
        try
        {
            var data = _encoding.GetBytes(text + WriteLineEnding);
            _networkStream.Write(data, 0, data.Length);
            _networkStream.Flush();

            logger?.Verbose($"发送数据: {data.Length} 字节 - {EscapeText(text + WriteLineEnding)}");
            return data.Length;
        }
        catch (Exception ex)
        {
            logger?.Error(ex, "发送数据失败");
            ErrorOccurred?.Invoke(this, ex);

            if (ex is IOException || ex is SocketException)
            {
                HandleDisconnection();
            }

            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task<string> SendAndReceiveAsync(
        string command,
        int timeoutMs = 3000,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => SendAndReceiveCore(command, ReadLineEnding, timeoutMs), cancellationToken);
    }

    public Task<string> SendAndReceiveAsync(
        string command,
        string terminator,
        int timeoutMs = 5000,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => SendAndReceiveCore(command, terminator, timeoutMs), cancellationToken);
    }

    /// <summary>
    /// 原子发送-等待响应：全程持锁，保证连接上同一时刻只有一条在途命令。
    /// 若发送与等待响应分两次取锁，另一个调用者会在间隙插入自己的命令，
    /// 导致响应错配（当前等待者收到前一条命令的响应而永久超时）。
    /// </summary>
    private string SendAndReceiveCore(
        string command,
        string terminator,
        int timeoutMs)
    {
        if (!IsConnected || _networkStream == null)
            throw new InvalidOperationException("TCP 客户端未连接");

        if (string.IsNullOrEmpty(terminator))
            throw new ArgumentException("结束符不能为空", nameof(terminator));

        _lock.Wait();
        try
        {
            // 发送（与响应等待同一把锁内，避免并发命令交错）
            try
            {
                var data = _encoding.GetBytes(command + WriteLineEnding);
                _networkStream.Write(data, 0, data.Length);
                _networkStream.Flush();
                logger?.Verbose($"发送数据: {data.Length} 字节 - {EscapeText(command)}");
            }
            catch (Exception ex)
            {
                logger?.Error(ex, "发送数据失败");
                ErrorOccurred?.Invoke(this, ex);
                if (ex is IOException or SocketException)
                    HandleDisconnection();
                throw;
            }

            // 注册响应等待（响应可能在注册前已到达并滞留在缓冲区，先匹配已有数据）
            var signal = new ManualResetEventSlim(false);

            lock (_bufferLock)
            {
                _currentTerminator = terminator;
                _responseText = null;
                _responseSignal = signal;

                var terminatorIndex = _receiveBuffer.ToString().IndexOf(terminator, StringComparison.Ordinal);
                if (terminatorIndex >= 0)
                {
                    _responseText = _receiveBuffer.ToString(0, terminatorIndex);
                    _receiveBuffer.Remove(0, terminatorIndex + terminator.Length);
                    signal.Set();
                }
            }

            if (!signal.Wait(timeoutMs))
            {
                logger?.Warning($"等待响应超时 ({timeoutMs}ms)");
                lock (_bufferLock)
                {
                    // 清掉本次超时残留的半截数据，避免污染下一次请求的匹配
                    _receiveBuffer.Clear();
                }
                throw new TimeoutException($"在 {timeoutMs}ms 内未收到以 {EscapeLineEnding(terminator)} 结尾的响应");
            }

            if (_connectionLost)
                throw new IOException("连接已断开");

            var response = _responseText ?? string.Empty;
            logger?.Verbose($"接收到响应: {response.Length} 字符 - {EscapeText(response)}");
            return response;
        }
        finally
        {
            lock (_bufferLock)
            {
                _responseSignal = null;
                _currentTerminator = null;
                _responseText = null;
            }
            _lock.Release();
        }
    }

    public Task FlushAsync()
        => Task.Run(FlushCore);

    private void FlushCore()
    {
        if (!IsConnected) return;

        _lock.Wait();
        try
        {
            lock (_bufferLock)
            {
                _receiveBuffer.Clear();
            }

            logger?.Verbose("接收缓冲区已清空");
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> PingAsync(int timeoutMs = 1000)
    {
        if (!IsConnected) return false;

        try
        {
            var response = await SendAndReceiveAsync("PING", timeoutMs).ConfigureAwait(false);
            return !string.IsNullOrEmpty(response);
        }
        catch
        {
            return false;
        }
    }

    private string EscapeLineEnding(string lineEnding)
    {
        return lineEnding switch
        {
            "\r\n" => "\\r\\n",
            "\r" => "\\r",
            "\n" => "\\n",
            _ => $"\"{lineEnding}\""
        };
    }

    private string EscapeText(string text)
    {
        return text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _isManualDisconnect = true;
        _connectionLost = true;

        StopBackgroundThreads();

        _lock.Dispose();

        GC.SuppressFinalize(this);
    }
}