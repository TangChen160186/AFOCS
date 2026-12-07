using AFOCS.Infrastructure;

namespace AFOCS.Devices.OpticalPowerMeters;

/// <summary>单个通道（口子）的跳线功率配置</summary>
public class JumperOffsetChannelConfig
{
    public int ChannelNumber { get; set; }

    /// <summary>光开关组号（1-16），0 表示未绑定</summary>
    public int OpticalSwitchGroup { get; set; }

    /// <summary>产品发光功率（dBm）。写入功率计的 offset = 产品发光功率 − 跳线实际功率</summary>
    public double ProductPower { get; set; }

    /// <summary>跳线1 对应的实际功率（dBm）</summary>
    public double Jumper1Power { get; set; }

    /// <summary>跳线2 对应的实际功率（dBm）</summary>
    public double Jumper2Power { get; set; }
}

/// <summary>单个槽位的跳线 offset 配置</summary>
public class JumperOffsetSlotConfig
{
    public int SlotNumber { get; set; }

    /// <summary>槽位类型：TX 功率 / RX 回损 / 光源</summary>
    public OpticalChannelType SlotType { get; set; } = OpticalChannelType.TXPower;

    public List<JumperOffsetChannelConfig> Channels { get; set; } = [];
}

/// <summary>跳线 offset 配置基类</summary>
public class JumperOffsetConfig
{
    public List<JumperOffsetSlotConfig> Slots { get; set; } = CreateDefaultSlots();

    /// <summary>默认配置：槽位 1-2 为光源，3-4 为 RX，5-6 为 TX，每个槽位含通道 1-4（offset 默认为 0）</summary>
    private static List<JumperOffsetSlotConfig> CreateDefaultSlots()
    {
        var slots = new List<JumperOffsetSlotConfig>();

        for (int slot = 1; slot <= 6; slot++)
        {
            var channels = new List<JumperOffsetChannelConfig>();
            for (int ch = 1; ch <= 4; ch++)
                channels.Add(new JumperOffsetChannelConfig { ChannelNumber = ch });

            slots.Add(new JumperOffsetSlotConfig
            {
                SlotNumber = slot,
                SlotType = slot switch
                {
                    <= 2 => OpticalChannelType.LightSource,
                    <= 4 => OpticalChannelType.RXReturnLoss,
                    _ => OpticalChannelType.TXPower,
                },
                Channels = channels,
            });
        }

        return slots;
    }
}

[ConfigPath("设备/功率计/左工位跳线偏移")]
public class JumperOffsetConfigLeft : JumperOffsetConfig;

[ConfigPath("设备/功率计/右工位跳线偏移")]
public class JumperOffsetConfigRight : JumperOffsetConfig;
