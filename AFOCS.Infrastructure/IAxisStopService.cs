namespace AFOCS.Infrastructure;

/// <summary>
/// 轴停止服务：停止指定工位的所有轴（EtherCAT 总线轴 + 雅克贝斯直连轴）。
/// emergency=true 时使用急停模式，否则使用普通停止。
/// 由应用层实现（依赖具体运动设备），供流程编辑器等 UI 在取消执行时调用。
/// </summary>
public interface IAxisStopService
{
    Task StopAllAxesAsync(WorkPos workPos, bool emergency);
}
