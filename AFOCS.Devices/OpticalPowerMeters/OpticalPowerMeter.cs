using AFOCS.Communication;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.Devices.OpticalPowerMeters;

public abstract class OpticalPowerMeter<TConfig>(ITcpClient tcpClient, IConfigService configService, ILogger logger)
    : IOpticalPowerMeter
    where TConfig : OpticalPowerMeterConfig, new()
{
    private OpticalPowerMeterConfig _config = new();
    private JumperOffsetConfig _jumperConfig = new();
    private List<OpticalChannelConfig> _channels = [];
    private CancellationTokenSource? _cts;

    public bool IsConnected => tcpClient.IsConnected;
    public abstract WorkPos WorkPos { get; }
    public bool IsMonitoring { get; private set; }

    /// <summary>本工位对应的插损（跳线偏移）配置文件类型（JumperOffsetConfigLeft/Right）</summary>
    protected abstract Type JumperConfigType { get; }

    public event EventHandler<OpticalPowerDataChangedEventArgs>? DataChanged;

    public OpticalPowerMeterConfig GetConfig() => _config.Clone();

    public async Task SaveConfigAsync(OpticalPowerMeterConfig config)
    {
        _config = config.Clone();
        await configService.SaveAsync(typeof(TConfig), _config);
    }

    /// <summary>当前工位的插损（跳线偏移）配置（初始化时加载）</summary>
    public JumperOffsetConfig GetJumperConfig() => _jumperConfig;

    /// <summary>保存插损配置并同步重建轮询通道列表</summary>
    public async Task SaveJumperConfigAsync(JumperOffsetConfig config)
    {
        _jumperConfig = config;
        await configService.SaveAsync(JumperConfigType, config);
        RebuildChannels();
    }

    #region 轮询

    public Task StartMonitoring()
    {
        if (IsMonitoring)
            return Task.CompletedTask;

        _cts = new CancellationTokenSource();
        IsMonitoring = true;
        int interval = _config.PollIntervalMs;
        logger.Information("[{Type}] 功率计后台轮询已启动，间隔 {Interval}ms", GetType().Name, interval);
        Task.Run(() => PollLoopAsync(interval, _cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    public void StopMonitoring()
    {
        if (!IsMonitoring)
            return;

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        IsMonitoring = false;
        logger.Information("[{Type}] 功率计后台轮询已停止", GetType().Name);
    }

    /// <summary>
    /// 从插损（跳线偏移）配置中展开要轮询的槽位/通道及其类型（TX/RX/光源）。
    /// 结果缓存到 _channels，由初始化与保存插损配置时触发重建。
    /// </summary>
    private void RebuildChannels()
    {
        var channels = new List<OpticalChannelConfig>();
        foreach (var slot in (_jumperConfig.Slots ?? []).OrderBy(s => s.SlotNumber))
        {
            foreach (var ch in (slot.Channels ?? []).OrderBy(c => c.ChannelNumber))
            {
                channels.Add(new OpticalChannelConfig
                {
                    Slot = slot.SlotNumber,
                    Channel = ch.ChannelNumber,
                    ChannelType = slot.SlotType,
                });
            }
        }
        _channels = channels;
    }

    private async Task PollLoopAsync(int intervalMs, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(intervalMs, ct);
                if (!IsConnected)
                    continue;

                var readings = new List<OpticalPowerReading>();
                foreach (var group in _channels
                    .Where(c => c.ChannelType != OpticalChannelType.LightSource
                                && c.Slot is >= 1 and <= 10 && c.Channel is >= 1 and <= 4)
                    .GroupBy(c => c.Slot))
                {
                    int slot = group.Key;
                    var result = await GetOpmPowerAsync(slot);
                    if (!result.IsSuccess || result.Data is not { } values)
                        continue;
                    
                    foreach (var chCfg in group)
                    {
                        int ch = chCfg.Channel;
                        if (ch - 1 >= values.Length)
                            continue;

                        var v = values[ch - 1];
                        readings.Add(new OpticalPowerReading
                        {
                            Slot = slot,
                            Channel = ch,
                            PowerDbm = v,
                            ChannelType = chCfg.ChannelType,
                        });
                    }
                }

                if (readings.Count > 0)
                    DataChanged?.Invoke(this, new OpticalPowerDataChangedEventArgs(readings));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.Error(ex, "[{Type}] 功率计轮询异常", GetType().Name);
            }
        }
    }

    #endregion

    public async Task<Result> InitializeAsync(CancellationToken token = default)
    {
        var config = await configService.LoadAsync<TConfig>();
        if (config == null)
        {
            config = new TConfig();
            await configService.SaveAsync(config);
        }
        _config = config;

        // 插损（跳线偏移）配置与功率计配置一样在初始化时加载，并展开为轮询通道列表
        var jumper = await configService.LoadAsync(JumperConfigType);
        if (jumper is JumperOffsetConfig jumperConfig)
            _jumperConfig = jumperConfig;
        else
        {
            _jumperConfig = new JumperOffsetConfig();
            await configService.SaveAsync(JumperConfigType, _jumperConfig);
        }
        RebuildChannels();
    
        TcpClientConfig tcpClientConfig = new TcpClientConfig
        {
            IpAddress = _config.Ip,
            Port = _config.Port,
            ConnectTimeout = _config.TimeoutMs,
            ReadLineEnding = "\n",
        };
        var success = await tcpClient.ConnectAsync(tcpClientConfig);
        if (success)
        {
            await StartMonitoring();
            return Result.Success("光功率计机箱初始化成功");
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
        StopMonitoring();
        tcpClient.Dispose();
    }

    #region OS光源
    public async Task<Result<bool>> GetOsReadyAsync(int slot)
    {
        if (!IsConnected) 
            return Result<bool>.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:READY?";
            var res = await tcpClient.SendAndReceiveAsync(command);

            if(string.IsNullOrWhiteSpace(res) || (res != "1" && res != "0"))
                return Result<bool>.Fail(ResultCode.Fail, $"未知返回数据:{res}");
            return Result<bool>.Success(res.Equals("1"));
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<bool>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result<bool>> GetOsStatusAsync(int slot, int channel)
    {
        if (!IsConnected) 
            return Result<bool>.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:STATus?";
            var res = await tcpClient.SendAndReceiveAsync(command);
            if (string.IsNullOrWhiteSpace(res) || (res != "1" && res != "0"))
                return Result<bool>.Fail(ResultCode.Fail, $"未知返回数据:{res}");
            return Result<bool>.Success(res.Equals("1"));
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<bool>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result> SetOsStatusAsync(int slot, int channel, int value)
    {
        if (!IsConnected)
            return Result.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:STATus {value}";
            logger.Verbose($"发送指令:{command}");
            await tcpClient.SendWithoutResponseAsync(command);
            return Result.Success();
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result> SetOsPowerAsync(int slot, int channel, double power)
    {
        if (!IsConnected) 
            return Result.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:POWer {power:F3}";
            logger.Verbose($"发送指令:{command}");
            await tcpClient.SendWithoutResponseAsync(command);
            return Result.Success();
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result<double>> GetOsPowerAsync(int slot, int channel)
    {
        if (!IsConnected) 
            return Result<double>.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:POWer?";
            var res = await tcpClient.SendAndReceiveAsync(command);
            if (double.TryParse(res, out var power))
                return Result<double>.Success(power);
            return Result<double>.Fail(ResultCode.Fail, $"未知返回数据:{res}");
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<double>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result<double[]>> GetOsPowerAsync(int slot)
    {
        if (!IsConnected) 
            return Result<double[]>.Fail(ResultCode.Fail, "未连接设备");
        List<double> powers = new List<double>();
        try
        {
            string command = $":SLOT{slot}:POWer?";
            var res = await tcpClient.SendAndReceiveAsync(command);
            var splits = res.Split(",");
            if (splits.Length < 1)
                return Result<double[]>.Fail(ResultCode.Fail, $"未知返回数据:{res}");
            foreach (var split in splits)
            {
                if (double.TryParse(split, out var power))
                    powers.Add(power);
                else
                    return Result<double[]>.Fail(ResultCode.Fail, $"未知返回数据:{res}");
            }
            return Result<double[]>.Success(powers.ToArray());
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<double[]>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result> SetOsDacAsync(int slot, int channel, int dac)
    {
        if (!IsConnected)
            return Result.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:DAC {dac}";
            logger.Verbose($"发送指令:{command}");
            await tcpClient.SendWithoutResponseAsync(command);
            return Result.Success();
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result<int>> GetOsDacAsync(int slot, int channel)
    {
        if (!IsConnected)
            return Result<int>.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:DAC?";
            var res = await tcpClient.SendAndReceiveAsync(command);
            if (int.TryParse(res, out var dac))
                return Result<int>.Success(dac);
            return Result<int>.Fail(ResultCode.Fail, $"未知返回数据:{res}");
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<int>.Fail(ResultCode.Fail, e.Message, e);
        }
    }


    #endregion

    #region 功率计
    public Task<Result<bool>> GetOpmReadyAsync(int slot)
        => GetOsReadyAsync(slot);

    public Task<Result<double>> GetOpmPowerAsync(int slot, int channel)
        => GetOsPowerAsync(slot, channel);
    public Task<Result<double[]>> GetOpmPowerAsync(int slot)
        => GetOsPowerAsync(slot);
        

    public async Task<Result> SetOpmOffsetAsync(int slot, int channel, double offset)
    {
        if (!IsConnected) return Result.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:OFFSET {offset:F3}";
            var result  = await tcpClient.SendAndReceiveAsync(command);
            if(result == "1")
                return Result.Success();
            else 
                return Result.Fail(ResultCode.Fail, $"设置Offset失败{result}");

        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    public async Task<Result<double>> GetOpmOffsetAsync(int slot, int channel)
    {
        if (!IsConnected) 
            return Result<double>.Fail(ResultCode.Fail, "未连接设备");
        try
        {
            string command = $":SLOT{slot}:CHANnel{channel}:OFFSET?";
            var res = await tcpClient.SendAndReceiveAsync(command);
            if (double.TryParse(res, out var offset))
                return Result<double>.Success(offset);
            return Result<double>.Fail(ResultCode.Fail, $"未知返回数据:{res}");
        }
        catch (Exception e)
        {
            logger.Error(e.Message);
            return Result<double>.Fail(ResultCode.Fail, e.Message, e);
        }
    }

    #endregion
}