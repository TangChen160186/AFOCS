using AFOCS.Infrastructure;

namespace AFOCS.Devices.OpticalSwitch;

public interface IOpticalSwitch: IDevice
{
    /// <summary>状态轮询结果变化时触发（group -> channel）</summary>
    event EventHandler<OpticalSwitchStatusChangedEventArgs>? StatusChanged;

    OpticalSwitchConfig GetConfig();
    Task SaveConfigAsync(OpticalSwitchConfig config);
    public Task<Result<bool>> SwitchChannelAsync(int group, int channel);

    public Task<Result<bool>> SwitchChannelAsync(int[] groups, int[] channels);

    public Task<Result<Dictionary<int,int>>> GetAllChannelStatusAsync();

    /// <summary>
    /// 获取内部维护的通道状态表快照（group -> channel），不访问硬件。
    /// 该表在初始化以及每次成功切换通道后更新。
    /// </summary>
    IReadOnlyDictionary<int, int> GetChannelStatus();

    public Task<Result<string>> GetSnAsync();

    public Task<Result<string>> GetPnAsync();
}

/// <summary>光开关状态变化事件参数（group -> channel）</summary>
public class OpticalSwitchStatusChangedEventArgs : EventArgs
{
    public IReadOnlyDictionary<int, int> ChannelStatus { get; }

    public OpticalSwitchStatusChangedEventArgs(IReadOnlyDictionary<int, int> channelStatus)
        => ChannelStatus = channelStatus;
}