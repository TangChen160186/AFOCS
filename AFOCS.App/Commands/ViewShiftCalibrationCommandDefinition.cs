using AFOCS.Framework.Framework.Commands;

namespace AFOCS.App.Commands;

[CommandDefinition]
public class ViewShiftCalibrationCommandDefinition : CommandDefinition
{
    public override string Name => "View.ShiftCalibration";

    public override string Text => "开班校准";

    public override string ToolTip => "打开开班校准窗口（读取 / 记录标模 / 校验偏差 / 查看历史）";
}
