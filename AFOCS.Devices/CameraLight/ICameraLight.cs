using AFOCS.Infrastructure;

namespace AFOCS.Devices.CameraLight;

public enum CameraLightChannel : byte
{
    A,
    B,
    C,
    D
}

/// <summary>
/// 串口光源控制器公共契约：按通道设置亮度（0~255）。
/// 5V 与 24V 光源是两台独立设备（各自一个串口与配置文件），故另有下面对应的强类型契约。
/// </summary>
public interface ICameraLight:IDevice
{
    Task<Result> SetLightBrightnessAsync(CameraLightChannel channel, byte brightness);
}

/// <summary>5V 光源控制器（串口，通道 A~D）。</summary>
public interface ICameraLight5V : ICameraLight
{
    CameraLight5VConfig GetConfig();
    Task SaveConfigAsync(CameraLight5VConfig config);
}

/// <summary>24V 光源控制器（串口，通道 A~D）。</summary>
public interface ICameraLight24V : ICameraLight
{
    CameraLight24VConfig GetConfig();
    Task SaveConfigAsync(CameraLight24VConfig config);
}