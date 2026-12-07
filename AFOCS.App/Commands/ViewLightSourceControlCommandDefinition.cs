using AFOCS.Framework.Framework.Commands;

namespace AFOCS.App.Commands;

[CommandDefinition]
public class ViewLightSourceControlCommandDefinition : CommandDefinition
{
    public override string Name => "View.LightSourceControl";

    public override string Text => "光源控制";

    public override string ToolTip => "打开光源控制面板，打开或关闭功率计光源通道";
}
