using AFOCS.Infrastructure;

namespace AFOCS.Devices.OpticalSwitch;

[ConfigPath("设备/光开关")]
public class OpticalSwitchConfig : ICloneable
{
    public string Ip { get; set; } = "192.168.1.188";
    public int Port { get; set; } = 1000;
    public int TimeoutMs { get; set; } = 3000;

    /// <summary>状态轮询间隔（毫秒），设备后台按此周期读取并广播光开关状态</summary>
    public int PollIntervalMs { get; set; } = 1000;

    public OpticalSwitchConfig Clone() => new()
    {
        Ip = Ip,
        Port = Port,
        TimeoutMs = TimeoutMs,
        PollIntervalMs = PollIntervalMs,
    };

    object ICloneable.Clone() => Clone();
}