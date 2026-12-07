namespace AFOCS.Devices.HeightGauge;

/// <summary>
/// 测高仪轮询数据事件参数。
/// </summary>
public class HeightDataChangedEventArgs(IReadOnlyList<string> heights) : EventArgs
{
    /// <summary>各通道原始返回字符串，索引 = 通道号 - 1，即 [0]=通道1 … [3]=通道4</summary>
    public IReadOnlyList<string> Heights { get; } = heights;
}
