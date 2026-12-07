using AFOCS.Communication;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Serilog;

namespace AFOCS.Devices.CameraLight;

/// <summary>
/// 串口光源控制器基类：按通道设置亮度（0~255），命令格式 <c>S{通道}{亮度:D4}#</c>。
/// 5V / 24V 光源协议一致，只有串口与配置文件不同，因此共用本实现。
/// </summary>
public abstract class CameraLightBase<TConfig>(
    ISerialPortClient serialPortClient,
    IConfigService configService,
    ILogger logger) : ICameraLight
    where TConfig : CameraLightConfig, new()
{
    private TConfig _config = new();

    /// <summary>设备名称（取具体类型上的 <see cref="System.ComponentModel.DescriptionAttribute"/>），用于日志与提示。</summary>
    protected string DeviceName => GetType().GetDescription();

    public bool IsConnected => serialPortClient.IsOpen;

    public WorkPos WorkPos => WorkPos.Left | WorkPos.Right;

    public TConfig GetConfig() => (TConfig)_config.Clone();

    public async Task SaveConfigAsync(TConfig config)
    {
        _config = (TConfig)config.Clone();
        await configService.SaveAsync(_config);
    }

    public async Task<Result> InitializeAsync(CancellationToken token = default)
    {
        var config = await configService.LoadAsync<TConfig>();
        if (config == null)
        {
            config = (TConfig)Activator.CreateInstance(typeof(TConfig))!;
            await configService.SaveAsync(config);
        }
        _config = config;

        SerialPortConfig serialPortConfig = new SerialPortConfig
        {
            PortName = config.PortName,
            BaudRate = config.BaudRate,
        };
        var success = await serialPortClient.OpenAsync(serialPortConfig, token);

        if (success)
            return Result.Success($"{DeviceName}初始化成功");

        return Result.Fail(ResultCode.Fail, "可能是 COM口不对");
    }

    public async Task<Result> StopAsync(CancellationToken token = default)
    {
        if (!IsConnected) return Result.Fail(ResultCode.Fail, "未连接设备");
        await serialPortClient.CloseAsync();
        return Result.Success();
    }

    public async Task<Result> ReConnectAsync(CancellationToken token = default)
    {
        await serialPortClient.CloseAsync();
        return await InitializeAsync(token);
    }

    public async Task<Result> SetLightBrightnessAsync(CameraLightChannel channel, byte brightness)
    {
        if (!IsConnected)
            return Result.Fail(ResultCode.Fail, "未连接设备");

        try
        {
            string command = $"S{channel.GetName()}{brightness:D4}#";
            await serialPortClient.WriteAsync(command);
            return Result.Success();
        }
        catch (Exception e)
        {
            logger.Error($"{DeviceName}发送指令失败:{e.Message}");
            return Result.Fail(ResultCode.Fail, $"{e.Message}", e);
        }
    }

    public void Dispose()
    {
        serialPortClient.Dispose();
    }
}
