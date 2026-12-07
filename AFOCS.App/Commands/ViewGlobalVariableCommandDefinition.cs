using AFOCS.Framework.Framework.Commands;

namespace AFOCS.App.Commands;

[CommandDefinition]
public class ViewGlobalVariableCommandDefinition : CommandDefinition
{
    public override string Name => "View.GlobalVariable";

    public override string Text => "全局变量";

    public override string ToolTip => "打开全局变量面板，管理命名 double 变量";
}
