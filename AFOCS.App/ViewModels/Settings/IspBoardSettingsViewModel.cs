using System.ComponentModel.Composition;
using System.Runtime.CompilerServices;
using AFOCS.Devices.IspBoard;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Microsoft.Win32;

namespace AFOCS.App.ViewModels.Settings;

[Export(typeof(ISettingsEditor))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class IspBoardSettingsViewModel : Screen, ISettingsEditor
{
    private readonly IIspBoardDevice _device;
    private readonly IConfigService _configService;
    private IspBoardConfig _config = new();
    private bool _isModify;

    private readonly string[] _modifyProperties =
    [
        nameof(ProductCfgFilePath),
        nameof(IpsnAppName), nameof(RxAdcAppName), nameof(RxAdcFormulaAppName),
        nameof(MpdInAppName), nameof(MpdOutAppName),
        nameof(MpdInFormulaAppName), nameof(MpdOutFormulaAppName),
        nameof(HeaterDacFormulaAppName), nameof(HeaterDacScanAppName), nameof(HeaterDacWriteAppName),
        nameof(RspPollingIntervalMs),
        nameof(LeftDeviceId), nameof(LeftDutSlot), nameof(LeftDutChannel),
        nameof(RightDeviceId), nameof(RightDutSlot), nameof(RightDutChannel),
    ];

    [ImportingConstructor]
    public IspBoardSettingsViewModel(IIspBoardDevice device, IConfigService configService)
    {
        _device = device;
        _configService = configService;
    }

    public string SettingsPageName => "ISP Board";
    public string SettingsPagePath => "设备配置";

    protected override async void OnViewAttached(object view, object context)
    {
        base.OnViewAttached(view, context);

        var config = await _configService.LoadAsync<IspBoardConfig>();
        if (config != null)
        {
            _config = config;
            LoadFromConfig();
        }

        RefreshConnectionStatus();
    }

    // ========== 连接状态 ==========

    public bool IsConnected => _device.IsConnected;

    // ========== 基础配置 ==========

    public string ProductCfgFilePath
    {
        get => _config.ProductCfgFilePath;
        set { if (_config.ProductCfgFilePath == value) return; _config.ProductCfgFilePath = value; NotifyOfPropertyChange(); }
    }

    public int RspPollingIntervalMs
    {
        get => _config.RspPollingIntervalMs;
        set { if (_config.RspPollingIntervalMs == value) return; _config.RspPollingIntervalMs = value; NotifyOfPropertyChange(); }
    }

    public string IpsnAppName
    {
        get => _config.IpsnAppName;
        set { if (_config.IpsnAppName == value) return; _config.IpsnAppName = value; NotifyOfPropertyChange(); }
    }
    public string RxAdcAppName
    {
        get => _config.RxAdcAppName;
        set { if (_config.RxAdcAppName == value) return; _config.RxAdcAppName = value; NotifyOfPropertyChange(); }
    }
    public string RxAdcFormulaAppName
    {
        get => _config.RxAdcFormulaAppName;
        set { if (_config.RxAdcFormulaAppName == value) return; _config.RxAdcFormulaAppName = value; NotifyOfPropertyChange(); }
    }
    public string MpdInAppName
    {
        get => _config.MpdInAppName;
        set { if (_config.MpdInAppName == value) return; _config.MpdInAppName = value; NotifyOfPropertyChange(); }
    }
    public string MpdOutAppName
    {
        get => _config.MpdOutAppName;
        set { if (_config.MpdOutAppName == value) return; _config.MpdOutAppName = value; NotifyOfPropertyChange(); }
    }
    public string MpdInFormulaAppName
    {
        get => _config.MpdInFormulaAppName;
        set { if (_config.MpdInFormulaAppName == value) return; _config.MpdInFormulaAppName = value; NotifyOfPropertyChange(); }
    }
    public string MpdOutFormulaAppName
    {
        get => _config.MpdOutFormulaAppName;
        set { if (_config.MpdOutFormulaAppName == value) return; _config.MpdOutFormulaAppName = value; NotifyOfPropertyChange(); }
    }
    public string HeaterDacFormulaAppName
    {
        get => _config.HeaterDacFormulaAppName;
        set { if (_config.HeaterDacFormulaAppName == value) return; _config.HeaterDacFormulaAppName = value; NotifyOfPropertyChange(); }
    }
    public string HeaterDacScanAppName
    {
        get => _config.HeaterDacScanAppName;
        set { if (_config.HeaterDacScanAppName == value) return; _config.HeaterDacScanAppName = value; NotifyOfPropertyChange(); }
    }
    public string HeaterDacWriteAppName
    {
        get => _config.HeaterDacWriteAppName;
        set { if (_config.HeaterDacWriteAppName == value) return; _config.HeaterDacWriteAppName = value; NotifyOfPropertyChange(); }
    }

    // ========== 左工位 ==========

    public int LeftDeviceId
    {
        get => _config.Left.DeviceId;
        set { if (_config.Left.DeviceId == value) return; _config.Left.DeviceId = value; NotifyOfPropertyChange(); }
    }
    public int LeftDutSlot
    {
        get => _config.Left.DutSlot;
        set { if (_config.Left.DutSlot == value) return; _config.Left.DutSlot = value; NotifyOfPropertyChange(); }
    }
    public int LeftDutChannel
    {
        get => _config.Left.DutChannel;
        set { if (_config.Left.DutChannel == value) return; _config.Left.DutChannel = value; NotifyOfPropertyChange(); }
    }

    // ========== 右工位 ==========

    public int RightDeviceId
    {
        get => _config.Right.DeviceId;
        set { if (_config.Right.DeviceId == value) return; _config.Right.DeviceId = value; NotifyOfPropertyChange(); }
    }
    public int RightDutSlot
    {
        get => _config.Right.DutSlot;
        set { if (_config.Right.DutSlot == value) return; _config.Right.DutSlot = value; NotifyOfPropertyChange(); }
    }
    public int RightDutChannel
    {
        get => _config.Right.DutChannel;
        set { if (_config.Right.DutChannel == value) return; _config.Right.DutChannel = value; NotifyOfPropertyChange(); }
    }

    // ========== 状态 ==========

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set { if (_isBusy == value) return; _isBusy = value; NotifyOfPropertyChange(); }
    }

    private string _statusMessage = string.Empty;
    public string StatusMessage
    {
        get => _statusMessage;
        set { if (_statusMessage == value) return; _statusMessage = value; NotifyOfPropertyChange(); }
    }

    public void RefreshConnectionStatus()
    {
        NotifyOfPropertyChange(() => IsConnected);
        StatusMessage = IsConnected ? "已连接" : "未连接";
    }

    // ========== 操作 ==========

    public void BrowseProductCfg()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "INI 配置文件 (*.ini)|*.ini|所有文件 (*.*)|*.*",
            Title = "选择产品配置文件",
        };
        if (dlg.ShowDialog() == true)
            ProductCfgFilePath = dlg.FileName;
    }

    public async Task SaveAsync()
    {
        IsBusy = true;
        StatusMessage = "正在保存...";
        try
        {
            await _configService.SaveAsync(_config);
            _isModify = false;
            StatusMessage = "配置已保存";
        }
        catch (Exception ex) { StatusMessage = $"保存异常: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    public async Task ReconnectAsync()
    {
        IsBusy = true;
        StatusMessage = "正在重连...";
        try
        {
            if (_isModify)
                await _configService.SaveAsync(_config);

            var result = await _device.ReConnectAsync();
            StatusMessage = result.IsSuccess ? "重连成功" : $"重连失败: {result.Message}";
        }
        catch (Exception ex) { StatusMessage = $"重连异常: {ex.Message}"; }
        finally
        {
            IsBusy = false;
            NotifyOfPropertyChange(() => IsConnected);
        }
    }

    // ========== ISettingsEditor ==========

    public void ApplyChanges()
    {
        if (_isModify) _ = SaveAsync();
    }

    // ========== NotifyOfPropertyChange ==========

    public override void NotifyOfPropertyChange([CallerMemberName] string? propertyName = null)
    {
        base.NotifyOfPropertyChange(propertyName);
        if (_modifyProperties.Contains(propertyName))
            _isModify = true;
    }

    // ========== 辅助 ==========

    private void LoadFromConfig()
    {
        NotifyOfPropertyChange(nameof(ProductCfgFilePath));
        NotifyOfPropertyChange(nameof(RspPollingIntervalMs));
        NotifyOfPropertyChange(nameof(IpsnAppName));
        NotifyOfPropertyChange(nameof(RxAdcAppName));
        NotifyOfPropertyChange(nameof(RxAdcFormulaAppName));
        NotifyOfPropertyChange(nameof(MpdInAppName));
        NotifyOfPropertyChange(nameof(MpdOutAppName));
        NotifyOfPropertyChange(nameof(MpdInFormulaAppName));
        NotifyOfPropertyChange(nameof(MpdOutFormulaAppName));
        NotifyOfPropertyChange(nameof(HeaterDacFormulaAppName));
        NotifyOfPropertyChange(nameof(HeaterDacScanAppName));
        NotifyOfPropertyChange(nameof(HeaterDacWriteAppName));
        NotifyOfPropertyChange(nameof(LeftDeviceId));
        NotifyOfPropertyChange(nameof(LeftDutSlot));
        NotifyOfPropertyChange(nameof(LeftDutChannel));
        NotifyOfPropertyChange(nameof(RightDeviceId));
        NotifyOfPropertyChange(nameof(RightDutSlot));
        NotifyOfPropertyChange(nameof(RightDutChannel));
    }

}
