using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Communication;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.Devices.HeightGauge;

[Export]
[Export(typeof(IHeightGauge))]
[Description("测高仪")]
[method: ImportingConstructor]
public class HeightGauge(ITcpClient tcpClient, IConfigService configService, ILogger logger)
    : IHeightGauge
{
    private HeightGaugeConfig _config = new();
    private CancellationTokenSource? _cts;
    private readonly Lock _lock = new();
    private readonly string[] _heights = new string[4]; // 通道 1~4 缓存原始字符串

    public bool IsConnected => tcpClient.IsConnected;
    public WorkPos WorkPos => WorkPos.Left | WorkPos.Right;
    public bool IsMonitoring { get; private set; }

    public event EventHandler<HeightDataChangedEventArgs>? DataChanged;

    public HeightGaugeConfig GetConfig() => _config.Clone();

    public async Task SaveConfigAsync(HeightGaugeConfig config)
    {
        _config = config.Clone();
        await configService.SaveAsync(_config);
    }

    public async Task<Result> InitializeAsync(CancellationToken token = default)
    {
        var config = await configService.LoadAsync<HeightGaugeConfig>();
        if (config == null)
        {
            config = new HeightGaugeConfig();
            await configService.SaveAsync(config);
        }
        _config = config;

        TcpClientConfig tcpClientConfig = new TcpClientConfig
        {
            IpAddress = config.Ip,
            Port = config.Port,
            ConnectTimeout = config.TimeoutMs,
        };
        var success = await tcpClient.ConnectAsync(tcpClientConfig);
        if (success)
        {
            StartMonitoring();
            return Result.Success("测高仪初始化成功");
        }

        return Result.Fail(ResultCode.Fail, "TCP连接失败");
    }

    public async Task<Result> StopAsync(CancellationToken token = default)
    {
        if (!IsConnected)
            return Result.Fail(ResultCode.Fail, "未连接设备");
        await tcpClient.DisconnectAsync();
        return Result.Success();
    }

    public async Task<Result> ReConnectAsync(CancellationToken token = default)
    {
        await tcpClient.DisconnectAsync();
        return await InitializeAsync(token);
    }


    public async Task<Result<double>> GetHeightAsync(int channel)
    {
        var textResult = await GetHeightTextAsync(channel);
        if (!textResult.IsSuccess)
            return Result<double>.Fail(textResult.Code, textResult.Message);

        if (double.TryParse(textResult.Data, out var result))
            return Result<double>.Success(result * 1000); // 转换为um

        return Result<double>.Fail(ResultCode.Fail, $"未知返回数据:{textResult.Data}");
    }

    public async Task<Result<string>> GetHeightTextAsync(int channel)
    {
        if (!IsConnected)
            return Result<string>.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $"MS,0{channel}";
            var res = await tcpClient.SendAndReceiveAsync(command, 3000);

            // 返回格式形如 "MS,01,+2.03"，直接取 "MS,01," 之后的原始字符串，不做数值解析
            var valueText = res?.Trim();
            var prefix = $"{command},";
            if (valueText != null && valueText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                valueText = valueText[prefix.Length..].Trim();

            return Result<string>.Success(valueText ?? string.Empty);
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<string>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    // ========== 后台轮询 ==========

    private string GetCachedHeight(int channel)
    {
        lock (_lock) return _heights[channel - 1];
    }

    public Task StartMonitoring()
    {
        if (IsMonitoring) return Task.CompletedTask;
        _cts = new CancellationTokenSource();
        IsMonitoring = true;
        int interval = _config.PollIntervalMs;
        
        logger.Information("测高仪后台轮询已启动，间隔 {Interval}ms", interval);
        Task.Run(() => PollLoopAsync(interval, _cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    public void StopMonitoring()
    {
        if (!IsMonitoring) return;
        _cts?.Cancel();

        _cts?.Dispose();
        _cts = null;

        IsMonitoring = false;
        logger.Information("测高仪后台轮询已停止");
    }

    private async Task PollLoopAsync(int intervalMs, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(intervalMs, ct);
                if (!IsConnected) continue;

                var heights = new string[4];
                var anySuccess = false;
                for (int ch = 1; ch <= 4; ch++)
                {
                    var result = await GetHeightTextAsync(ch);
                    if (result.IsSuccess)
                    {
                        heights[ch - 1] = result.Data ?? string.Empty;
                        anySuccess = true;
                    }
                    else
                    {
                        heights[ch - 1] = GetCachedHeight(ch); // 失败通道保留旧值
                    }
                }

                if (!anySuccess) continue;

                lock (_lock)
                {
                    Array.Copy(heights, _heights, heights.Length);
                    DataChanged?.Invoke(this, new HeightDataChangedEventArgs(heights));
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                logger.Error(ex, "测高仪轮询异常");
            }
        }
    }

    public void Dispose()
    {
        StopMonitoring();
        tcpClient.Dispose();
    }
}