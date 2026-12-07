using AFOCS.Framework.Framework.Commands;

namespace AFOCS.App.Commands;

[CommandDefinition]
public class ViewPermissionManagementCommandDefinition : CommandDefinition
{
    public override string Name => "View.PermissionManagement";

    public override string Text => "权限管理";

    public override string ToolTip => "管理登录账号与各角色权限";
}
