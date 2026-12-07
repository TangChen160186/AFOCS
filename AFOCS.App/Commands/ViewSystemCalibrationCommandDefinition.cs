using AFOCS.Framework.Framework.Commands;

namespace AFOCS.App.Commands;

[CommandDefinition]
public class ViewSystemCalibrationCommandDefinition : CommandDefinition
{
    public override string Name => "View.SystemCalibration";

    public override string Text => "系统校准";

    public override string ToolTip => "打开系统校准窗口（插损 / 跳线偏移补偿）";
}
