namespace AFOCS.Framework.Framework.Services
{
    /// <summary>用户角色。</summary>
    public enum UserRole
    {
        Administrator,
        Engineer,
        Operator
    }

    /// <summary>
    /// 权限服务：维护当前登录用户与角色，并提供菜单命令 / 设置页的权限查询。
    /// 由客户端（AFOCS.App）实现并导出，框架层通过此接口做统一权限拦截。
    /// </summary>
    public interface IPermissionService
    {
        bool IsLoggedIn { get; }

        string CurrentUserName { get; }

        UserRole CurrentRole { get; }

        bool IsAdmin { get; }

        /// <summary>登录校验，成功则写入当前用户与角色。</summary>
        Task<bool> LoginAsync(string userName, string password);

        void Logout();

        /// <summary>重新加载权限配置（管理员修改权限后调用）。</summary>
        Task ReloadAsync();

        /// <summary>当前角色是否允许执行指定命令（按命令 Name 判定）。</summary>
        bool IsCommandAllowed(string commandName);

        /// <summary>当前角色是否允许访问指定设置页（按页名 + 路径判定）。</summary>
        bool IsSettingsPageAllowed(string pageName, string pagePath);
    }

    /// <summary>权限键的生成规则，保证查询与配置一致。</summary>
    public static class PermissionKeys
    {
        public static string ForSettingsPage(string pageName, string pagePath)
            => string.IsNullOrEmpty(pagePath) ? pageName : pagePath + "\\" + pageName;
    }
}
