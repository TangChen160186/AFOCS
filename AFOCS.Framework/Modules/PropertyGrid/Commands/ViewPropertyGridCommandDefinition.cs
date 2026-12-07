using AFOCS.Framework.Framework.Commands;
using AFOCS.Framework.Properties;

namespace AFOCS.Framework.Modules.PropertyGrid.Commands
{
    [CommandDefinition]
    public class ViewPropertyGridCommandDefinition : CommandDefinition
    {
        public const string CommandName = "View.Properties";

        public override string Name => CommandName;

        public override string Text => Resources.ViewPropertiesCommandText;

        public override string ToolTip => Resources.ViewPropertiesCommandToolTip;
    }
}
