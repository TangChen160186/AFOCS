using System.ComponentModel.Composition;
using AFOCS.Framework.Framework.Menus;
using AFOCS.Framework.Modules.PropertyGrid.Commands;

namespace AFOCS.Framework.Modules.PropertyGrid
{
    public static class MenuDefinitions
    {
        [Export]
        public static readonly MenuItemDefinition ViewPropertiesMenuItem = new CommandMenuItemDefinition<ViewPropertyGridCommandDefinition>(
            MainMenu.MenuDefinitions.ViewPropertiesMenuGroup, 0);
    }
}
