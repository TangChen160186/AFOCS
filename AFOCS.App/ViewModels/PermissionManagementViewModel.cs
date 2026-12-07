using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Threading;
using System.Threading.Tasks;
using AFOCS.App.Models;
using AFOCS.App.Services;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Commands;
using AFOCS.Framework.Framework.Services;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

/// <summary>
/// 权限管理窗口：维护登录账号（增删 / 重置密码 / 调整角色），并为「工程 / 操作员」
/// 两个角色分配可用的菜单命令与设置页。管理员拥有全部权限，无需配置。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class PermissionManagementViewModel : WindowBase
{
    private readonly IConfigService _configService;
    private readonly IPermissionService _permissionService;
    private PermissionConfig _config = new();

    public ObservableCollection<UserItemViewModel> Users { get; } = new();

    // ===== 新增用户 =====
    public string NewUserName { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
    public UserRole NewUserRole { get; set; } = UserRole.Operator;

    // ===== 重置密码 =====
    private UserItemViewModel? _selectedUser;
    public UserItemViewModel? SelectedUser
    {
        get => _selectedUser;
        set => Set(ref _selectedUser, value);
    }

    public string ResetPasswordText { get; set; } = string.Empty;

    // ===== 角色权限 =====
    public IReadOnlyList<UserRole> EditableRoles { get; } = new[] { UserRole.Engineer, UserRole.Operator };

    public IReadOnlyList<UserRole> AllRoles { get; } = new[] { UserRole.Administrator, UserRole.Engineer, UserRole.Operator };

    private UserRole _selectedRole = UserRole.Engineer;
    public UserRole SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (Set(ref _selectedRole, value))
                RebuildPermissionTree();
        }
    }

    public ObservableCollection<PermissionGroupViewModel> Groups { get; } = new();

    private string _statusMessage = string.Empty;
    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    [ImportingConstructor]
    public PermissionManagementViewModel(IConfigService configService, IPermissionService permissionService)
    {
        _configService = configService;
        _permissionService = permissionService;
        DisplayName = "权限管理";
    }

    protected override async Task OnInitializeAsync(CancellationToken cancellationToken)
    {
        await base.OnInitializeAsync(cancellationToken);
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _config = await _configService.LoadAsync<PermissionConfig>() ?? new PermissionConfig();
        RebuildUsers();
        RebuildPermissionTree();
    }

    private void RebuildUsers()
    {
        Users.Clear();
        foreach (var user in _config.Users)
            Users.Add(new UserItemViewModel(user));
    }

    private void RebuildPermissionTree()
    {
        Groups.Clear();

        var roleEntry = _config.Roles.FirstOrDefault(r => r.Role == SelectedRole);

        var commandGroup = new PermissionGroupViewModel("菜单命令");
        foreach (var cmd in IoC.GetAll<CommandDefinitionBase>().OfType<CommandDefinition>().OrderBy(d => d.Text))
        {
            commandGroup.Items.Add(new PermissionNodeViewModel(
                cmd.Name, cmd.Text, roleEntry?.AllowedCommands.Contains(cmd.Name) ?? false));
        }

        var settingsGroup = new PermissionGroupViewModel("设置页面");
        foreach (var (key, display) in EnumerateSettingsPages())
        {
            settingsGroup.Items.Add(new PermissionNodeViewModel(
                key, display, roleEntry?.AllowedSettingsPages.Contains(key) ?? false));
        }

        Groups.Add(commandGroup);
        Groups.Add(settingsGroup);
    }

    private static IEnumerable<(string Key, string Display)> EnumerateSettingsPages()
    {
        var items = new List<(string, string)>();

        foreach (var editor in IoC.GetAll<ISettingsEditor>())
            items.Add((PermissionKeys.ForSettingsPage(editor.SettingsPageName, editor.SettingsPagePath),
                FormatSettingsDisplay(editor.SettingsPageName, editor.SettingsPagePath)));

        foreach (var editor in IoC.GetAll<ISettingsEditorAsync>())
            items.Add((PermissionKeys.ForSettingsPage(editor.SettingsPageName, editor.SettingsPagePath),
                FormatSettingsDisplay(editor.SettingsPageName, editor.SettingsPagePath)));

        return items
            .GroupBy(x => x.Item1)
            .Select(g => g.First())
            .OrderBy(x => x.Item2);
    }

    private static string FormatSettingsDisplay(string name, string path)
        => string.IsNullOrEmpty(path) ? name : $"{path.Replace('\\', '/')} / {name}";

    public async Task Save()
    {
        var roleEntry = _config.Roles.FirstOrDefault(r => r.Role == SelectedRole);
        if (roleEntry == null)
        {
            roleEntry = new RolePermissionEntry { Role = SelectedRole };
            _config.Roles.Add(roleEntry);
        }

        foreach (var group in Groups)
        {
            var allowed = group.Items.Where(i => i.IsChecked).Select(i => i.Key).ToList();
            if (group.Name == "菜单命令")
                roleEntry.AllowedCommands = allowed;
            else if (group.Name == "设置页面")
                roleEntry.AllowedSettingsPages = allowed;
        }

        await _configService.SaveAsync(_config);
        await _permissionService.ReloadAsync();
        StatusMessage = $"已保存「{RoleDisplay(SelectedRole)}」的权限配置";
    }

    public async Task AddUser()
    {
        var userName = NewUserName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(userName))
        {
            StatusMessage = "请输入用户名";
            return;
        }

        if (string.IsNullOrWhiteSpace(NewPassword))
        {
            StatusMessage = "请输入密码";
            return;
        }

        if (_config.Users.Any(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = "用户名已存在";
            return;
        }

        var salt = PermissionService.GenerateSalt();
        _config.Users.Add(new UserAccount
        {
            UserName = userName,
            Role = NewUserRole,
            Salt = salt,
            PasswordHash = PermissionService.HashPassword(NewPassword, salt),
        });

        await _configService.SaveAsync(_config);
        await _permissionService.ReloadAsync();

        RebuildUsers();
        NewUserName = string.Empty;
        NewPassword = string.Empty;
        StatusMessage = "用户已添加";
    }

    public async Task DeleteUser(UserItemViewModel user)
    {
        if (user == null)
            return;

        if (user.Role == UserRole.Administrator && _config.Users.Count(u => u.Role == UserRole.Administrator) <= 1)
        {
            StatusMessage = "至少保留一个管理员账号";
            return;
        }

        _config.Users.Remove(user.Account);
        await _configService.SaveAsync(_config);
        await _permissionService.ReloadAsync();

        RebuildUsers();
        StatusMessage = "用户已删除";
    }

    public async Task ResetPassword()
    {
        if (SelectedUser == null)
        {
            StatusMessage = "请先选择要重置密码的用户";
            return;
        }

        if (string.IsNullOrWhiteSpace(ResetPasswordText))
        {
            StatusMessage = "请输入新密码";
            return;
        }

        SelectedUser.Account.Salt = PermissionService.GenerateSalt();
        SelectedUser.Account.PasswordHash = PermissionService.HashPassword(ResetPasswordText, SelectedUser.Account.Salt);

        await _configService.SaveAsync(_config);
        await _permissionService.ReloadAsync();

        ResetPasswordText = string.Empty;
        StatusMessage = $"已重置「{SelectedUser.UserName}」的密码";
    }

    public string RoleDisplay(UserRole role) => role switch
    {
        UserRole.Administrator => "管理员",
        UserRole.Engineer => "工程",
        UserRole.Operator => "操作员",
        _ => role.ToString(),
    };
}

/// <summary>账号列表项。</summary>
public class UserItemViewModel : PropertyChangedBase
{
    private readonly UserAccount _account;

    public UserItemViewModel(UserAccount account)
    {
        _account = account;
    }

    public UserAccount Account => _account;

    public string UserName => _account.UserName;

    public UserRole Role
    {
        get => _account.Role;
        set
        {
            if (_account.Role == value)
                return;
            _account.Role = value;
            NotifyOfPropertyChange();
        }
    }

    public string RoleDisplay => Role switch
    {
        UserRole.Administrator => "管理员",
        UserRole.Engineer => "工程",
        UserRole.Operator => "操作员",
        _ => Role.ToString(),
    };
}

/// <summary>权限树分组。</summary>
public class PermissionGroupViewModel
{
    public PermissionGroupViewModel(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public ObservableCollection<PermissionNodeViewModel> Items { get; } = new();
}

/// <summary>单个权限项（命令或设置页），带勾选状态。</summary>
public class PermissionNodeViewModel : PropertyChangedBase
{
    private bool _isChecked;

    public PermissionNodeViewModel(string key, string display, bool isChecked)
    {
        Key = key;
        Display = display;
        _isChecked = isChecked;
    }

    public string Key { get; }

    public string Display { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set => Set(ref _isChecked, value);
    }
}
