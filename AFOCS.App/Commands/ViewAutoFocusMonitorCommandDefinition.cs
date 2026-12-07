using AFOCS.Framework.Framework.Commands;

namespace AFOCS.App.Commands;

[CommandDefinition]
public class ViewAutoFocusMonitorCommandDefinition : CommandDefinition
{
    public override string Name => "View.AutoFocusMonitor";

    public override string Text => "自动对焦监控";

    public override string ToolTip => "打开自动对焦监控面板，实时显示对焦过程中的清晰度曲线";
}
