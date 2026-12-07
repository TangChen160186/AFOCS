namespace AFOCS.Devices.OpticalPowerMeters;

/// <summary>单个功率计通道配置：槽位 + 通道号 + 类型（由插损配置展开得到，仅用于轮询）</summary>
public class OpticalChannelConfig
{
    public int Slot { get; set; }
    public int Channel { get; set; }
    public OpticalChannelType ChannelType { get; set; } = OpticalChannelType.TXPower;
}
