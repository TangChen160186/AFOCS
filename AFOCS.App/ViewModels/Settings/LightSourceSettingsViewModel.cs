using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.IO.Ports;
using System.Runtime.CompilerServices;
using AFOCS.App.Services;
using AFOCS.Devices.CameraLight;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels.Settings
{
    /// <summary>
    /// 光源控制器设置基类 —— 每个子类对应一台光源（5V / 24V），
    /// 各自有独立的串口与配置文件，界面完全一致。
    /// </summary>
    public abstract class LightSourceSettingsViewModel : Screen, ISettingsEditor
    {
        private readonly ICameraLight _device;
        private readonly IToastService _toastService;
        private readonly CameraLightConfig _config;
        private bool _isModify;

        private readonly string[] _modifyProperties =
        [
            nameof(PortName), nameof(BaudRate), nameof(TimeoutMs),
        ];

        /// <summary>光源名称（如「5V光源」），同时用作设置页标题与界面标题。</summary>
        public abstract string DeviceName { get; }

        /// <summary>把配置写回各自设备的强类型接口。</summary>
        protected abstract Task SaveConfigAsync(CameraLightConfig config);

        protected LightSourceSettingsViewModel(ICameraLight device, IToastService toastService, CameraLightConfig config)
        {
            _device = device;
            _toastService = toastService;
            _config = config;

            Channels = new ObservableCollection<LightChannelInfo>
            {
                new(CameraLightChannel.A, "通道 A"),
                new(CameraLightChannel.B, "通道 B"),
                new(CameraLightChannel.C, "通道 C"),
                new(CameraLightChannel.D, "通道 D"),
            };
        }

        protected override void OnViewAttached(object view, object context)
        {
            base.OnViewAttached(view, context);
            _ = ScanPortsAsync();
        }

        public string SettingsPageName => DeviceName;
        public string SettingsPagePath => "设备配置";

        // ========== 配置属性 ==========

        public string PortName
        {
            get => _config.PortName;
            set
            {
                if (_config.PortName == value) return;
                _config.PortName = value;
                NotifyOfPropertyChange();
            }
        }

        public int BaudRate
        {
            get => _config.BaudRate;
            set
            {
                if (_config.BaudRate == value) return;
                _config.BaudRate = value;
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

        public bool IsConnected => _device.IsConnected;

        public bool IsBusy
        {
            get;
            set => Set(ref field, value);
        }

        public string StatusMessage
        {
            get;
            set => Set(ref field, value);
        } = string.Empty;

        public void RefreshConnectionStatus()
        {
            NotifyOfPropertyChange(() => IsConnected);
            StatusMessage = IsConnected ? "已连接" : "未连接";
        }

        // ========== 端口扫描 ==========

        public ObservableCollection<string> AvailablePorts
        {
            get;
            set => Set(ref field, value);
        } = [];

        public bool IsScanning
        {
            get;
            set => Set(ref field, value);
        }

        public async Task ScanPortsAsync()
        {
            IsScanning = true;
            try
            {
                var ports = await Task.Run(SerialPort.GetPortNames);
                AvailablePorts = new ObservableCollection<string>(ports);
            }
            finally
            {
                IsScanning = false;
            }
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
                    await SaveConfigAsync(_config);
                    _isModify = false;
                }
                var result = await _device.ReConnectAsync();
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
                await SaveConfigAsync(_config);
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

        // ========== 通道控制 ==========

        public ObservableCollection<LightChannelInfo> Channels { get; }

        public async Task SetChannelBrightnessAsync(LightChannelInfo ch)
        {
            if (!IsConnected) { _toastService.ShowWarning("设备未连接，请先连接设备。"); return; }
            ch.IsBusy = true;
            try
            {
                var result = await _device.SetLightBrightnessAsync(ch.Channel, ch.Brightness);
                if (result.IsSuccess)
                    ch.AppliedBrightness = ch.Brightness;
            }
            finally
            {
                ch.IsBusy = false;
            }
        }

        // ========== ISettingsEditor ==========

        public override void NotifyOfPropertyChange([CallerMemberName] string? propertyName = null)
        {
            base.NotifyOfPropertyChange(propertyName);

            if (_modifyProperties.Contains(propertyName))
            {
                _isModify = true;
            }
        }

        public void ApplyChanges()
        {
            if (!_isModify) return;
            _ = SaveAsync();
        }
    }

    // ====================================================================
    // 两台光源
    // ====================================================================

    [Export(typeof(ISettingsEditor))]
    [PartCreationPolicy(CreationPolicy.NonShared)]
    public class LightSource5VSettingsViewModel : LightSourceSettingsViewModel
    {
        private readonly ICameraLight5V _device;

        [ImportingConstructor]
        public LightSource5VSettingsViewModel(ICameraLight5V device, IToastService toastService,
            IConfigService configService)
            : base(device, toastService,
                Task.Run(() => configService.LoadAsync<CameraLight5VConfig>()).GetAwaiter().GetResult()
                ?? new CameraLight5VConfig())
        {
            _device = device;
        }

        public override string DeviceName => "5V光源";

        protected override Task SaveConfigAsync(CameraLightConfig config)
            => _device.SaveConfigAsync((CameraLight5VConfig)config);
    }

    [Export(typeof(ISettingsEditor))]
    [PartCreationPolicy(CreationPolicy.NonShared)]
    public class LightSource24VSettingsViewModel : LightSourceSettingsViewModel
    {
        private readonly ICameraLight24V _device;

        [ImportingConstructor]
        public LightSource24VSettingsViewModel(ICameraLight24V device, IToastService toastService,
            IConfigService configService)
            : base(device, toastService,
                Task.Run(() => configService.LoadAsync<CameraLight24VConfig>()).GetAwaiter().GetResult()
                ?? new CameraLight24VConfig())
        {
            _device = device;
        }

        public override string DeviceName => "24V光源";

        protected override Task SaveConfigAsync(CameraLightConfig config)
            => _device.SaveConfigAsync((CameraLight24VConfig)config);
    }

    // ========== 光源通道信息 ==========

    public class LightChannelInfo : PropertyChangedBase
    {
        public LightChannelInfo(CameraLightChannel channel, string name)
        {
            Channel = channel;
            Name = name;
        }

        public CameraLightChannel Channel { get; }
        public string Name { get; }

        public byte Brightness
        {
            get;
            set => Set(ref field, value);
        } = 128;

        public uint AppliedBrightness
        {
            get;
            set => Set(ref field, value);
        }

        public bool IsBusy
        {
            get;
            set => Set(ref field, value);
        }
    }
}
