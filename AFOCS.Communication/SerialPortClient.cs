using System.ComponentModel.Composition;
using System.IO.Ports;
using System.Text;
using System.Threading;
using Serilog;

namespace AFOCS.Communication;

[Export(typeof(ISerialPortClient))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[method: ImportingConstructor]
public class SerialPortClient(ILogger logger) : ISerialPortClient, IDisposable
{
    private SerialPort? _serialPort;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Thread? _readThread;
    private volatile bool _disposed;
    private volatile bool _isManualClose;
    private readonly Encoding _encoding = Encoding.ASCII;

    private readonly StringBuilder _receiveBuffer = new();
    private readonly object _bufferLock = new();
    private string? _currentTerminator;
    private string? _responseText;
    private ManualResetEventSlim? _responseSignal;

    public bool IsOpen => _serialPort?.IsOpen ?? false;
    public string WriteLineEnding { get; private set; } = "\r\n";
    public string ReadLineEnding { get; private set; } = "\r\n";

    public event EventHandler<string>? DataReceived;
    public event EventHandler<Exception>? ErrorOccurred;
    public event EventHandler? PortClosed;
    public event EventHandler? PortOpened;

    public Task<bool> OpenAsync(SerialPortConfig config, CancellationToken cancellationToken = default)
        => Task.Run(() => OpenCore(config), cancellationToken);

    private bool OpenCore(SerialPortConfig config)
    {
        _lock.Wait();
        try
        {
            if (IsOpen)
            {
                logger?.Warning("串口已经打开，请先关闭当前连接");
                return false;
            }

            _serialPort = new SerialPort
            {
                PortName = config.PortName,
                BaudRate = config.BaudRate,
                DataBits = config.DataBits,
                StopBits = (StopBits)config.StopBits,
                Parity = (Parity)config.Parity,
                ReadTimeout = config.ReadTimeout,
                WriteTimeout = config.WriteTimeout,
                ReadBufferSize = config.ReceiveBufferSize,
                Handshake = Handshake.None,
                DtrEnable = false,
                RtsEnable = false,
                Encoding = _encoding
            };

            WriteLineEnding = config.WriteLineEnding;
            ReadLineEnding = config.ReadLineEnding;

            _serialPort.Open();
            _serialPort.DiscardInBuffer();
            _serialPort.DiscardOutBuffer();

            _isManualClose = false;

            lock (_bufferLock)
            {
                _receiveBuffer.Clear();
            }

            _readThread = new Thread(ReadLoop) { IsBackground = true, Name = "SerialPortClient.ReadLoop" };
            _readThread.Start();

            logger.Information($"串口 {config.PortName} 打开成功，写入结束符: {EscapeLineEnding(WriteLineEnding)}，读取结束符: {EscapeLineEnding(ReadLineEnding)}");
            PortOpened?.Invoke(this, EventArgs.Empty);

            return true;
        }
        catch (Exception ex)
        {
            logger.Error(ex, $"打开串口 {config.PortName} 失败");
            ErrorOccurred?.Invoke(this, ex);
            _serialPort?.Dispose();
            _serialPort = null;
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task CloseAsync()
        => Task.Run(CloseCore);

    private void CloseCore()
    {
        _lock.Wait();
        try
        {
            bool wasOpen = IsOpen;

            _isManualClose = true;

            // 关闭端口以解除读线程阻塞
            _serialPort?.Close();
            _serialPort?.Dispose();
            _serialPort = null;

            // 等待读线程退出
            var readThread = _readThread;
            _readThread = null;
            if (readThread != null && readThread != Thread.CurrentThread && !readThread.Join(2000))
            {
                logger?.Warning("读线程未能及时退出");
            }

            lock (_bufferLock)
            {
                // 解除正在等待响应的调用方（防御性：正常持锁期间不会有等待方）
                _responseSignal?.Set();
                _responseSignal = null;
                _currentTerminator = null;
                _responseText = null;
                _receiveBuffer.Clear();
            }

            if (wasOpen)
            {
                logger.Information("串口已关闭");
                PortClosed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            logger.Error(ex, "关闭串口时发生错误");
            ErrorOccurred?.Invoke(this, ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    private void ReadLoop()
    {
        try
        {
            while (!_disposed && !_isManualClose)
            {
                var port = _serialPort;
                if (port == null) break;

                try
                {
                    if (!port.IsOpen) break;

                    if (port.BytesToRead > 0)
                    {
                        var buffer = new byte[port.BytesToRead];
                        var bytesRead = port.BaseStream.Read(buffer, 0, buffer.Length);

                        if (bytesRead <= 0) continue;

                        var receivedText = _encoding.GetString(buffer, 0, bytesRead);

                        lock (_bufferLock)
                        {
                            _receiveBuffer.Append(receivedText.TrimStart());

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
                    else
                    {
                        Thread.Sleep(10);
                    }
                }
                catch (InvalidOperationException)
                {
                    // 端口已被关闭（含 ObjectDisposedException）
                    break;
                }
                catch (IOException)
                {
                    if (_disposed || _isManualClose) break;
                    logger?.Warning("串口读取异常，端口可能已关闭");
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

    public Task<int> WriteAsync(string text, CancellationToken cancellationToken = default)
        => Task.Run(() => WriteCore(text), cancellationToken);

    private int WriteCore(string text)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("串口未打开");
        }

        _lock.Wait();
        try
        {
            var data = _encoding.GetBytes(text + WriteLineEnding);
            _serialPort!.BaseStream.Write(data, 0, data.Length);
            _serialPort.BaseStream.Flush();

            logger.Verbose($"发送数据: {data.Length} 字节 - {EscapeText(text + WriteLineEnding)}");
            return data.Length;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "发送数据失败");
            ErrorOccurred?.Invoke(this, ex);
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
    /// </summary>
    private string SendAndReceiveCore(
        string command,
        string terminator,
        int timeoutMs)
    {
        if (!IsOpen)
            throw new InvalidOperationException("串口未打开");

        if (string.IsNullOrEmpty(terminator))
            throw new ArgumentException("结束符不能为空", nameof(terminator));

        _lock.Wait();
        try
        {
            // 发送（与响应等待同一把锁内，避免并发命令交错）
            try
            {
                var data = _encoding.GetBytes(command + WriteLineEnding);
                _serialPort!.BaseStream.Write(data, 0, data.Length);
                _serialPort.BaseStream.Flush();
                logger.Verbose($"发送数据: {data.Length} 字节 - {EscapeText(command + WriteLineEnding)}");
            }
            catch (Exception ex)
            {
                logger.Error(ex, "发送数据失败");
                ErrorOccurred?.Invoke(this, ex);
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
                logger.Warning($"等待响应超时 ({timeoutMs}ms)");
                lock (_bufferLock)
                {
                    // 清掉本次超时残留的半截数据，避免污染下一次请求的匹配
                    _receiveBuffer.Clear();
                }
                throw new TimeoutException($"在 {timeoutMs}ms 内未收到以 {EscapeLineEnding(terminator)} 结尾的响应");
            }

            var response = _responseText ?? string.Empty;
            logger.Verbose($"接收到响应: {response.Length} 字符 - {EscapeText(response)}");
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
        if (!IsOpen) return;

        _lock.Wait();
        try
        {
            _serialPort?.DiscardInBuffer();
            _serialPort?.DiscardOutBuffer();

            lock (_bufferLock)
            {
                _receiveBuffer.Clear();
            }

            logger.Verbose("串口缓冲区已清空");
        }
        finally
        {
            _lock.Release();
        }
    }

    public string[] GetAvailablePorts()
    {
        return SerialPort.GetPortNames();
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
        return text.Replace("\r", "\\r").Replace("\n", "\\n\\r").Replace("\t", "\\t");
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _isManualClose = true;

        _serialPort?.Close();
        _serialPort?.Dispose();
        _serialPort = null;

        var readThread = _readThread;
        _readThread = null;
        if (readThread != null && readThread != Thread.CurrentThread)
            readThread.Join(2000);

        _lock.Dispose();

        GC.SuppressFinalize(this);
    }
}