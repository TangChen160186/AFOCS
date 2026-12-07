namespace AFOCS.Devices.OpticalPowerMeters;

/// <summary>一次轮询读取到的单通道功率</summary>
public class OpticalPowerReading
{
    public int Slot { get; init; }
    public int Channel { get; init; }
    public double PowerDbm { get; init; }
    public OpticalChannelType ChannelType { get; init; }
}

/// <summary>功率计轮询数据变更事件</summary>
public class OpticalPowerDataChangedEventArgs(IReadOnlyList<OpticalPowerReading> readings) : EventArgs
{
    public IReadOnlyList<OpticalPowerReading> Readings { get; } = readings;
}
