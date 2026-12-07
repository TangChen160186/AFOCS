using AFOCS.Framework.Framework;
using AFOCS.Infrastructure;

namespace AFOCS.FlowNodeEditor.Services;

/// <summary>
/// 流程编辑器的「编辑期工位」入口。
/// <para>
/// 背景：部分节点属性（IO 信号、相机、示教点、压力传感器、功率计槽位等）只对某一个工位有意义，
/// 需要按工位过滤属性面板的下拉候选项。但 Xceed PropertyGrid 的 <c>[ItemsSource(typeof(X))]</c>
/// 强制要求数据源类型具备无参构造函数，无法把工位作为构造参数传入。
/// </para>
/// <para>
/// 因此工位经由 <see cref="EditContextStore"/> 以「环境上下文」的形式传递：
/// <c>NodeEditorDocumentViewModel.EditContext</c> 暴露工具栏选择的工位（与运行时
/// <c>FlowExecutor</c> 注入的 <c>context["WorkPos"]</c> 是同一个值），属性面板刷新时会把它写入该存储，
/// 下拉数据源则在 <c>GetValues()</c> 中读取 <see cref="Station"/> 完成过滤。
/// </para>
/// </summary>
public static class NodeEditContext
{
    /// <summary>
    /// 当前编辑工位。上下文缺失或为 0（未指定）时回退为 <see cref="WorkPos.Left"/>
    /// （与 <c>NodeEditorDocumentViewModel.GlobalWorkPos</c> 的默认值一致）。
    /// </summary>
    public static WorkPos Station
        => EditContextStore.Current is WorkPos workPos && workPos != 0
            ? workPos
            : WorkPos.Left;

    /// <summary>
    /// 判断某个带工位归属的候选项是否对当前工位可用。
    /// <c>Left | Right</c> 表示「通用」，任何工位都可用。
    /// </summary>
    public static bool Allows(WorkPos item)
        => item.HasFlag(Station);

    /// <summary>
    /// 按名称的 <c>Left_</c> / <c>Right_</c> 前缀判断是否属于当前工位
    /// （用于 IO 信号枚举：成员名带左右前缀，而三色灯、蜂鸣器等通用信号无前缀）。
    /// 无左右前缀的通用项始终可用。
    /// </summary>
    public static bool AllowsStationPrefix(string name)
    {
        if (name.StartsWith("Left_", StringComparison.Ordinal))
            return Station == WorkPos.Left;

        if (name.StartsWith("Right_", StringComparison.Ordinal))
            return Station == WorkPos.Right;

        return true;
    }
}
