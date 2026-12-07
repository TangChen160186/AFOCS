using System.ComponentModel.Composition;
using System.Threading.Tasks;
using AFOCS.Framework.Framework.Services;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

/// <summary>
/// 登录窗口：校验用户名 / 密码，成功则写入当前角色并返回 true。
/// 设备初始化完成后由启动界面以模态方式弹出。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class LoginViewModel : Screen
{
    private readonly IPermissionService _permissionService;

    private string _userName = string.Empty;
    public string UserName
    {
        get => _userName;
        set => Set(ref _userName, value);
    }

    /// <summary>密码由 PasswordBox 通过 code-behind 写入。</summary>
    public string Password { get; set; } = string.Empty;

    private string _errorMessage = string.Empty;
    public string ErrorMessage
    {
        get => _errorMessage;
        set => Set(ref _errorMessage, value);
    }

    [ImportingConstructor]
    public LoginViewModel(IPermissionService permissionService)
    {
        _permissionService = permissionService;
        DisplayName = "登录";
    }

    public async Task Login()
    {
        ErrorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(UserName) || string.IsNullOrWhiteSpace(Password))
        {
            ErrorMessage = "请输入用户名和密码";
            return;
        }

        if (await _permissionService.LoginAsync(UserName.Trim(), Password))
        {
            await TryCloseAsync(true);
        }
        else
        {
            ErrorMessage = "用户名或密码错误";
        }
    }

    public Task Cancel() => TryCloseAsync(false);
}
