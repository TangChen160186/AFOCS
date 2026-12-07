using AFOCS.Infrastructure;

namespace AFOCS.Devices.CameraLight;

/// <summary>
/// 串口光源控制器配置（5V / 24V 字段相同）。基类不直接落盘，仅供派生类继承。
/// </summary>
public class CameraLightConfig : ICloneable
{
    public string PortName { get; set; } = "COM1";
    public int BaudRate { get; set; } = 19200;
    public int TimeoutMs { get; set; } = 3000;

    /// <summary>浅拷贝即可 —— 字段全为值类型，且 <see cref="MemberwiseClone"/> 会保留派生类型。</summary>
    public CameraLightConfig Clone() => (CameraLightConfig)MemberwiseClone();

    object ICloneable.Clone() => Clone();
}

/// <summary>5V 光源控制器配置。</summary>
[ConfigPath("设备/5V光源")]
public class CameraLight5VConfig : CameraLightConfig;

/// <summary>24V 光源控制器配置。</summary>
[ConfigPath("设备/24V光源")]
public class CameraLight24VConfig : CameraLightConfig;