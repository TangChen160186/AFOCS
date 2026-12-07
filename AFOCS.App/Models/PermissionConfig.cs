using AFOCS.Framework.Framework.Services;
using AFOCS.Infrastructure;

namespace AFOCS.App.Models;

/// <summary>
/// 权限管理配置：用户列表 + 各角色（工程 / 操作员）的菜单命令与设置页授权。
/// 通过 IConfigService 持久化到 Configs/权限管理.json。
/// </summary>
[ConfigPath("权限管理")]
public class PermissionConfig
{
    public List<UserAccount> Users { get; set; } = new();

    public List<RolePermissionEntry> Roles { get; set; } = new();
}

/// <summary>登录账号。</summary>
public class UserAccount
{
    public string UserName { get; set; } = string.Empty;

    public UserRole Role { get; set; } = UserRole.Operator;

    public string PasswordHash { get; set; } = string.Empty;

    public string Salt { get; set; } = string.Empty;
}

/// <summary>单个角色（工程 / 操作员）的权限集合。管理员拥有全部权限，无需配置。</summary>
public class RolePermissionEntry
{
    public UserRole Role { get; set; }

    public List<string> AllowedCommands { get; set; } = new();

    public List<string> AllowedSettingsPages { get; set; } = new();
}
