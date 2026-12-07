using System.ComponentModel;
using AFOCS.Infrastructure;

namespace AFOCS.Devices.OpticalPowerMeters;

/// <summary>通道类型：TX 功率 / RX 回损 / 光源（复用同一功率读取指令，仅业务含义/单位不同）</summary>
public enum OpticalChannelType
{
    [Description("TX 功率")]
    TXPower = 0,

    [Description("RX 回损")]
    RXReturnLoss = 1,

    [Description("光源")]
    LightSource = 2,
}

public class OpticalPowerMeterConfig : ICloneable
{
    public string Ip { get; set; } = "192.168.0.200";
    public int Port { get; set; } = 3498;
    public int TimeoutMs { get; set; } = 3000;

    /// <summary>轮询间隔（ms）</summary>
    public int PollIntervalMs { get; set; } = 200;

    public OpticalPowerMeterConfig Clone() => new()
    {
        Ip = Ip,
        Port = Port,
        TimeoutMs = TimeoutMs,
        PollIntervalMs = PollIntervalMs,
    };

    object ICloneable.Clone() => Clone();
}

[ConfigPath("设备/功率计/左工位")]
public class OpticalPowerMeterConfigLeft : OpticalPowerMeterConfig
{
    public OpticalPowerMeterConfigLeft() => Ip = "192.168.0.200";
}

[ConfigPath("设备/功率计/右工位")]
public class OpticalPowerMeterConfigRight : OpticalPowerMeterConfig
{
    public OpticalPowerMeterConfigRight() => Ip = "192.168.0.201";
}
