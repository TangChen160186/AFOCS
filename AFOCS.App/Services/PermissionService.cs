using System.ComponentModel.Composition;
using System.Security.Cryptography;
using System.Text;
using AFOCS.App.Models;
using AFOCS.Framework.Framework.Commands;
using AFOCS.Framework.Framework.Services;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Serilog;

namespace AFOCS.App.Services;

[Export(typeof(IPermissionService))]
public class PermissionService : IPermissionService
{
    /// <summary>权限管理窗口对应的命令名（管理员专属）。</summary>
    public const string PermissionManagementCommandName = "View.PermissionManagement";

    /// <summary>系统设置命令名。</summary>
    public const string SettingsCommandName = "Tools.Options";

    private readonly IConfigService _configService;
    private readonly ILogger _logger;
    private PermissionConfig? _config;

    public bool IsLoggedIn { get; private set; }

    public string CurrentUserName { get; private set; } = string.Empty;

    public UserRole CurrentRole { get; private set; }

    public bool IsAdmin => IsLoggedIn && CurrentRole == UserRole.Administrator;

    [ImportingConstructor]
    public PermissionService(IConfigService configService, ILogger logger)
    {
        _configService = configService;
        _logger = logger;
    }

    public async Task<bool> LoginAsync(string userName, string password)
    {
        await EnsureLoadedAsync();

        var user = _config!.Users.FirstOrDefault(u =>
            string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase));
        if (user == null)
            return false;

        if (!VerifyPassword(password, user.PasswordHash, user.Salt))
            return false;

        CurrentUserName = user.UserName;
        CurrentRole = user.Role;
        IsLoggedIn = true;
        return true;
    }

    public void Logout()
    {
        IsLoggedIn = false;
        CurrentUserName = string.Empty;
        CurrentRole = UserRole.Operator;
    }

    public async Task ReloadAsync()
    {
        _config = await _configService.LoadAsync<PermissionConfig>();
        if (_config == null || _config.Users.Count == 0)
        {
            _config = CreateDefaultConfig();
            await _configService.SaveAsync(_config);
        }
    }

    public bool IsCommandAllowed(string commandName)
    {
        if (IsAdmin)
            return true;
        if (!IsLoggedIn)
            return false;

        var entry = GetRoleEntry(CurrentRole);
        if (entry == null)
            return true; // 未配置的角色默认放开，避免误锁

        return entry.AllowedCommands.Contains(commandName);
    }

    public bool IsSettingsPageAllowed(string pageName, string pagePath)
    {
        if (IsAdmin)
            return true;
        if (!IsLoggedIn)
            return false;

        var entry = GetRoleEntry(CurrentRole);
        if (entry == null)
            return true;

        return entry.AllowedSettingsPages.Contains(PermissionKeys.ForSettingsPage(pageName, pagePath));
    }

    // ===== 密码哈希 =====

    public static string GenerateSalt()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    public static string HashPassword(string password, string salt)
    {
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(salt + password)));
    }

    private static bool VerifyPassword(string password, string hash, string salt)
        => string.Equals(HashPassword(password, salt), hash, StringComparison.Ordinal);

    // ===== 加载 / 默认配置 =====

    private async Task EnsureLoadedAsync()
    {
        if (_config != null)
            return;

        await ReloadAsync();
    }

    private RolePermissionEntry? GetRoleEntry(UserRole role)
        => _config?.Roles.FirstOrDefault(r => r.Role == role);

    private PermissionConfig CreateDefaultConfig()
    {
        var allCommands = EnumerateCommandNames().ToList();
        var allSettingsPages = EnumerateSettingsPageKeys().ToList();

        var config = new PermissionConfig
        {
            Users =
            {
                CreateUser("admin", UserRole.Administrator, "123456"),
                CreateUser("engineer", UserRole.Engineer, "123456"),
                CreateUser("operator", UserRole.Operator, "123456"),
            },
            Roles =
            {
                new RolePermissionEntry
                {
                    Role = UserRole.Engineer,
                    AllowedCommands = allCommands.Where(c => c != PermissionManagementCommandName).ToList(),
                    AllowedSettingsPages = allSettingsPages.ToList(),
                },
                new RolePermissionEntry
                {
                    Role = UserRole.Operator,
                    AllowedCommands = allCommands
                        .Where(c => c != PermissionManagementCommandName && c != SettingsCommandName)
                        .ToList(),
                    AllowedSettingsPages = new List<string>(),
                },
            },
        };

        return config;
    }

    private static UserAccount CreateUser(string userName, UserRole role, string password)
    {
        var salt = GenerateSalt();
        return new UserAccount
        {
            UserName = userName,
            Role = role,
            Salt = salt,
            PasswordHash = HashPassword(password, salt),
        };
    }

    private static IEnumerable<string> EnumerateCommandNames()
        => IoC.GetAll<CommandDefinitionBase>().OfType<CommandDefinition>().Select(d => d.Name).OrderBy(x => x);

    private static IEnumerable<string> EnumerateSettingsPageKeys()
        => IoC.GetAll<ISettingsEditor>()
            .Select(e => PermissionKeys.ForSettingsPage(e.SettingsPageName, e.SettingsPagePath))
            .Concat(IoC.GetAll<ISettingsEditorAsync>()
                .Select(e => PermissionKeys.ForSettingsPage(e.SettingsPageName, e.SettingsPagePath)))
            .Distinct()
            .OrderBy(x => x);
}
