using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Serilog;

namespace AFOCS.App.ViewModels.Settings;

/// <summary>
/// 手柄方向设置页：按左/右工位分别配置手柄控制面板各运动轴按钮的移动方向是否反向。
/// 手柄面板在点动时会根据当前工位读取对应配置并应用方向。
/// </summary>
[Export(typeof(ISettingsEditor))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class GamepadDirectionSettingsViewModel : Screen, ISettingsEditor
{
    private readonly IConfigService _configService;
    private readonly ILogger _logger;
    private readonly GamepadDirectionConfig _config = new();

    [ImportingConstructor]
    public GamepadDirectionSettingsViewModel(IConfigService configService, ILogger logger)
    {
        _configService = configService;
        _logger = logger;
        Load();
    }

    private async void Load()
    {
        var loaded = await _configService.LoadAsync<GamepadDirectionConfig>();
        if (loaded != null)
        {
            CopyFrom(loaded);
            StatusMessage = "配置已加载";
        }
        else
        {
            StatusMessage = "暂无配置，勾选后点击保存";
        }

        NotifyOfPropertyChange(null);
    }

    public string SettingsPageName => "手柄方向";

    public string SettingsPagePath => "设备配置";

    private string _statusMessage = "";
    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    /// <summary>左工位方向配置</summary>
    public StationGamepadDirection LeftConfig => _config.Left;

    /// <summary>右工位方向配置</summary>
    public StationGamepadDirection RightConfig => _config.Right;

    public async Task SaveAsync()
    {
        var ok = await _configService.SaveAsync(_config);
        StatusMessage = ok ? "配置已保存" : "保存失败，请查看日志";
        _logger.Information("手柄方向配置保存结果: {Result}", ok);
    }

    public void ApplyChanges() => _ = SaveAsync();

    private void CopyFrom(GamepadDirectionConfig source)
    {
        CopyStation(source.Left, _config.Left);
        CopyStation(source.Right, _config.Right);
    }

    private static void CopyStation(StationGamepadDirection source, StationGamepadDirection target)
    {
        target.Camera.X = source.Camera.X;
        target.Camera.Y = source.Camera.Y;
        target.Camera.Z = source.Camera.Z;
        target.Camera.Side = source.Camera.Side;

        target.LeftRot.X = source.LeftRot.X;
        target.LeftRot.Y = source.LeftRot.Y;
        target.LeftRot.Z = source.LeftRot.Z;

        target.RightRot.X = source.RightRot.X;
        target.RightRot.Y = source.RightRot.Y;
        target.RightRot.Z = source.RightRot.Z;

        target.AkribisL.X = source.AkribisL.X;
        target.AkribisL.Y = source.AkribisL.Y;
        target.AkribisL.Z = source.AkribisL.Z;

        target.AkribisR.X = source.AkribisR.X;
        target.AkribisR.Y = source.AkribisR.Y;
        target.AkribisR.Z = source.AkribisR.Z;
    }
}
