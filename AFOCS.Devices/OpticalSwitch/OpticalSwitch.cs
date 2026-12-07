using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text;
using AFOCS.Communication;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.Devices.OpticalSwitch;

[Export]
[Export(typeof(IOpticalSwitch))]
[Description("光开关")]
[method: ImportingConstructor]
public class OpticalSwitch(ITcpClient tcpClient, IConfigService configService, ILogger logger)
    : IOpticalSwitch
{
    private OpticalSwitchConfig _config = new();

    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private bool _isPolling;

    public event EventHandler<OpticalSwitchStatusChangedEventArgs>? StatusChanged;

    /// <summary>
    /// 内部维护的通道状态表（group -> channel），不访问硬件即可读取。
    /// 初始化时全部置为口子 0，之后每次成功切换或主动读取状态时更新。
    /// </summary>
    private readonly ConcurrentDictionary<int, int> _channelStatus = new();

    public bool IsConnected => tcpClient.IsConnected;
    public WorkPos WorkPos => WorkPos.Left | WorkPos.Right;

    public OpticalSwitchConfig GetConfig() => _config.Clone();

    public async Task SaveConfigAsync(OpticalSwitchConfig config)
    {
        _config = config.Clone();
        await configService.SaveAsync(_config);
    }

    public async Task<Result> InitializeAsync(CancellationToken token = default)
    {
        var config = await configService.LoadAsync<OpticalSwitchConfig>();
        if (config == null)
        {
            config = new OpticalSwitchConfig();
            await configService.SaveAsync(config);
        }
        _config = config;

        TcpClientConfig tcpClientConfig = new TcpClientConfig
        {
            IpAddress = config.Ip,
            Port = config.Port,
        };
        var success = await tcpClient.ConnectAsync(tcpClientConfig);
        if (success)
        {
            // 初始化时把所有 16 组切换到第一个口子（通道 0）
            var groups = Enumerable.Range(1, 16).ToArray();
            var channels = Enumerable.Repeat(0, 16).ToArray();
            var switchResult = await SwitchChannelAsync(groups, channels);
            if (!switchResult.IsSuccess || switchResult.Data is not true)
            {
                logger.Warning("光开关初始化：将所有组切换到口子1失败: {Message}", switchResult.Message);
            }

            // 无论切换结果如何，内部状态表默认初始为「所有组在口子 0」，
            // 供 ISP Board 等消费方直接读取缓存状态，避免每次轮询访问硬件。
            foreach (var g in groups)
                _channelStatus[g] = 0;

            StartPolling();
            return Result.Success("光开关初始化成功");
        }

        return Result.Fail(ResultCode.Fail, "TCP连接失败");
    }

    public async Task<Result> ReConnectAsync(CancellationToken token = default)
    {
        await tcpClient.DisconnectAsync();
        return await InitializeAsync(token);
    }

    public void Dispose()
    {
        StopPolling();
        tcpClient.Dispose();
    }


    public async Task<Result<bool>> SwitchChannelAsync(int group, int channel)
    {
        if (!IsConnected)
            return Result<bool>.Fail(ResultCode.Fail, "设备未连接");
        try
        {
            string command = $"SW {group:D2} {channel:D2}";
            var result = await tcpClient.SendAndReceiveAsync(command);

            if(string.IsNullOrWhiteSpace(result))
                return Result<bool>.Fail(ResultCode.Fail, "返回的数据为空");
            var trimResult = result.Trim();
            var split = trimResult.Split(" ");


            if (split.Length != 3 || !int.TryParse(split[1], out var g) || !int.TryParse(split[2], out var c))
                return Result<bool>.Fail(ResultCode.Fail, $"返回数据未知格式:{result}");

            if(g == group && c == channel)
            {
                _channelStatus[group] = channel;
                return Result<bool>.Success(true, "切换通道成功");
            }
            return Result<bool>.Success(false, "切换通道失败,返回的数据和传入不一致");
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<bool>.Fail(ResultCode.Fail, e.Message, e);
        }
            
    }

    public async Task<Result<bool>> SwitchChannelAsync(int[] groups, int[] channels)
    {
        ArgumentException.ThrowIfNullOrEmpty(nameof(groups));
        ArgumentException.ThrowIfNullOrEmpty(nameof(channels));

        if (!IsConnected) 
            return Result<bool>.Fail(ResultCode.Fail, "设备未连接");
        if (groups.Length > 16 || channels.Length > 16 || groups.Length != channels.Length)
            return Result<bool>.Fail(ResultCode.Fail, "参数个数不对");
        try
        {
            StringBuilder command = new StringBuilder("SW");
            int length = groups.Length;
            for (int i = 0; i < length; i++)
            {
                int group = groups[i];
                int channel = channels[i];
                command.Append($" {group:D2} {channel:D2}");
            }
            var result = await tcpClient.SendAndReceiveAsync(command.ToString());
            if (string.IsNullOrWhiteSpace(result))
                return Result<bool>.Fail(ResultCode.Fail, "返回的数据为空");

            var trimResult = result.Trim();
            var split = trimResult.Split(" ");
            if (split.Length != length * 2 + 1)
                return Result<bool>.Fail(ResultCode.Fail, $"返回数据未知格式:{result}");
            for (int i = 0; i < length; i++)
            {
                int group = groups[i];
                int channel = channels[i];
                if (!int.TryParse(split[i*2+1], out var g) || !int.TryParse(split[i*2+2], out var c))
                    return Result<bool>.Fail(ResultCode.Fail, $"返回数据未知格式:{result}");
                if(group!=g || channel!= c)
                    return Result<bool>.Success(false, $"通道切换失败,返回的数据和传入不一致");
            }

            for (int i = 0; i < length; i++)
                _channelStatus[groups[i]] = channels[i];

            return Result<bool>.Success(true, "切换通道成功");
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<bool>.Fail(ResultCode.Fail, e.Message, e);
        }
            
    }

    public async Task<Result<Dictionary<int, int>>> GetAllChannelStatusAsync()
    {
        if (!IsConnected) 
            return Result<Dictionary<int, int>>.Fail(ResultCode.Fail, "设备未连接");

        try
        {
            string command = new string("SW ?");
            logger.Verbose($"发送指令:{command}");
            var result = await tcpClient.SendAndReceiveAsync(command);

            if (string.IsNullOrWhiteSpace(result))
                return Result<Dictionary<int, int>>.Fail(ResultCode.Fail, "返回的数据为空");
            var trimResult = result[2..].Trim();
            
            var split = trimResult.Split(" ");

            if (split.Length != 32)
                return Result<Dictionary<int, int>>.Fail(ResultCode.Fail, $"返回数据未知格式:{result}");

            Dictionary<int,int> channelStatus = new Dictionary<int,int>();

            for (int i = 0; i < 16; i++)
            {
                if (!int.TryParse(split[i * 2], out var g) || !int.TryParse(split[i * 2 + 1], out var c))
                    return Result<Dictionary<int, int>>.Fail(ResultCode.Fail, $"返回数据未知格式:{result}");
                channelStatus[g] = c;
            }

            // 刷新内部状态表，保持缓存与硬件一致
            foreach (var kv in channelStatus)
                _channelStatus[kv.Key] = kv.Value;

            return Result<Dictionary<int,int>>.Success(channelStatus);
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<Dictionary<int, int>>.Fail(ResultCode.Fail, e.Message, e);
        }
           
    }

    /// <summary>获取内部维护的通道状态表快照（不访问硬件）。</summary>
    public IReadOnlyDictionary<int, int> GetChannelStatus()
        => _channelStatus.ToDictionary(kv => kv.Key, kv => kv.Value);

    public async Task<Result<string>> GetSnAsync()
    {
        if (!IsConnected) 
            return Result<string>.Fail(ResultCode.Fail, "设备未连接");
        try
        {
            string command = new string("SN ?");
            logger.Verbose($"发送指令:{command}");
            var result = await tcpClient.SendAndReceiveAsync(command);
            return Result<string>.Success(result);
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<string>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result<string>> GetPnAsync()
    {
        if (!IsConnected)
            return Result<string>.Fail(ResultCode.Fail, "设备未连接");
        try
        {
            string command = new string("PN ?");
            logger.Verbose($"发送指令:{command}");
            var result = await tcpClient.SendAndReceiveAsync(command);
            return Result<string>.Success(result);
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<string>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    // ========== 状态轮询 ==========

    private void StartPolling()
    {
        if (_isPolling) return;
        _cts = new CancellationTokenSource();
        _isPolling = true;
        var interval = _config.PollIntervalMs > 0 ? _config.PollIntervalMs : 1000;
        _pollTask = Task.Run(() => PollLoopAsync(interval, _cts.Token), _cts.Token);
        logger.Information("光开关状态轮询已启动，间隔 {Interval}ms", interval);
    }

    private void StopPolling()
    {
        if (!_isPolling) return;
        _cts?.Cancel();
        try { _pollTask?.GetAwaiter().GetResult(); } catch { /* 忽略轮询退出异常 */ }
        _cts?.Dispose();
        _cts = null;
        _pollTask = null;
        _isPolling = false;
        logger.Information("光开关状态轮询已停止");
    }

    private async Task PollLoopAsync(int intervalMs, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(intervalMs, ct);
                if (!IsConnected) continue;

                var result = await GetAllChannelStatusAsync();
                if (result.IsSuccess && result.Data is { } status)
                    StatusChanged?.Invoke(this, new OpticalSwitchStatusChangedEventArgs(status));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                logger.Error(ex, "光开关状态轮询异常");
            }
        }
    }
}