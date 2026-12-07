using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Runtime.CompilerServices;
using System.Windows;
using AFOCS.Devices.ProgrammablePowerSupply;
using AFOCS.Framework.Modules.Settings;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels.Settings;

[Export(typeof(ISettingsEditor))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class PowerSupplySettingsViewModel : Screen, ISettingsEditor
{
    private readonly IProgrammablePowerSupply _powerSupply;
    private readonly ProgrammablePowerSupplyConfig _config;
    private bool _isModify;

    private readonly string[] _modifyProperties =
    [
        nameof(VisaAddress), nameof(TimeoutMs),
    ];
    [ImportingConstructor]
    public PowerSupplySettingsViewModel(IProgrammablePowerSupply powerSupply)
    {
        _powerSupply = powerSupply;

        _config = _powerSupply.GetConfig();
    }

    public string SettingsPageName => "可编程电源";

    public string SettingsPagePath => "设备配置";

    // ========== 生命周期 ==========

    protected override void OnViewAttached(object view, object context)
    {
        base.OnViewAttached(view, context);
        _ = ScanAndRefreshAsync();

        if (view is FrameworkElement fe)
            fe.Unloaded += OnViewUnloaded;
    }

    private void OnViewUnloaded(object? sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe)
            fe.Unloaded -= OnViewUnloaded;
    }

    private async Task ScanAndRefreshAsync()
    {
        await ScanAvailableResources();
    }

    // ========== 配置属性 ==========

    public string VisaAddress
    {
        get => _config.VisaAddress;
        set
        {
            if (_config.VisaAddress == value) return;
            _config.VisaAddress = value;
            NotifyOfPropertyChange();
        }
    }

    public int TimeoutMs
    {
        get => _config.TimeoutMs;
        set
        {
            if (_config.TimeoutMs == value) return;
            _config.TimeoutMs = value;
            NotifyOfPropertyChange();
        }
    }

    // ========== 连接状态 ==========

    public bool IsConnected => _powerSupply.IsConnected;

    public bool IsBusy
    {
        get;
        set=> Set(ref field, value);
    }

    public string StatusMessage
    {
        get;
        set=> Set(ref field, value);
    } = string.Empty;

    public void RefreshConnectionStatus()
    {
        NotifyOfPropertyChange(() => IsConnected);
        StatusMessage = IsConnected ? "已连接" : "未连接";
    }

    // ========== 操作 ==========

    public async Task ReconnectAsync()
    {
        IsBusy = true;
        StatusMessage = "正在重连...";
        try
        {
            if (_isModify)
            {
                await _powerSupply.SaveConfigAsync(_config);
                _isModify = false;
            }
            var result = await _powerSupply.ReConnectAsync();
            StatusMessage = result.IsSuccess ? "重连成功" : $"重连失败: {result.Message}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"重连异常: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyOfPropertyChange(() => IsConnected);
        }
    }

    public async Task SaveAsync()
    {
        IsBusy = true;
        StatusMessage = "正在保存...";
        try
        {
            await _powerSupply.SaveConfigAsync(_config);
            _isModify = false;
            StatusMessage = "配置已保存";
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存异常: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ========== 扫描 ==========

    public ObservableCollection<string> AvailableResources
    {
        get;
        set=> Set(ref field, value);
    } = [];

    public bool IsScanning
    {
        get;
        set=> Set(ref field, value);
    }

    public async Task ScanAvailableResources()
    {
        IsScanning = true;
        try
        {
            var resources = await Task.Run(() => ProgrammablePowerSupply.GetAvailableResources());
            AvailableResources = [.. resources];
        }
        finally
        {
            IsScanning = false;
        }
    }

    // ========== ISettingsEditor ==========

    public override void NotifyOfPropertyChange([CallerMemberName]string? propertyName = null)
    {
        base.NotifyOfPropertyChange(propertyName);

        if (_modifyProperties.Contains(propertyName))
        {
            _isModify = true;
        }
    }

      
    public void ApplyChanges()
    {
        if(_isModify)
            _ = SaveAsync();
    }
}