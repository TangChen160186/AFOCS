using AFOCS.Infrastructure;

namespace AFOCS.FlowNodeEditor.Services;

/// <summary>自动对焦采样消息类型</summary>
public enum AutoFocusSampleType
{
    /// <summary>搜索开始（曲线图应清空重绘）</summary>
    Start,

    /// <summary>单个采样点（含轴位置与清晰度分数）</summary>
    Sample,

    /// <summary>搜索结束（含最佳位置与最佳清晰度）</summary>
    End,
}

/// <summary>
/// 自动对焦采样消息 —— 自动对焦节点执行期间通过 IEventAggregator 实时发布，供曲线面板订阅。
/// </summary>
public class AutoFocusSampleMessage
{
    /// <summary>当前工位（左/右），用于信息展示</summary>
    public WorkPos WorkPos { get; init; }

    /// <summary>消息类型</summary>
    public AutoFocusSampleType Type { get; init; }

    /// <summary>轴位置（脉冲），仅 Sample 有效</summary>
    public double Position { get; init; }

    /// <summary>清晰度分数，仅 Sample 有效</summary>
    public double Score { get; init; }

    /// <summary>最佳焦点位置（脉冲），仅 End 有效</summary>
    public double BestPosition { get; init; }

    /// <summary>最佳清晰度分数，仅 End 有效</summary>
    public double BestScore { get; init; }
}
