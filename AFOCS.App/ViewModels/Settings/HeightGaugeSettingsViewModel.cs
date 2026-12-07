using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Runtime.CompilerServices;
using System.Windows;
using AFOCS.Devices.HeightGauge;
using AFOCS.Framework.Modules.Settings;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels.Settings
{
    [Export(typeof(ISettingsEditor))]
    [PartCreationPolicy(CreationPolicy.NonShared)]
    public class HeightGaugeSettingsViewModel : Screen, ISettingsEditor
    {
        private readonly IHeightGauge _heightGauge;
        private readonly HeightGaugeConfig _config = new();
        private bool _isModify;

        private readonly string[] _modifyProperties =
        [
            nameof(Ip), nameof(Port), nameof(TimeoutMs), nameof(PollIntervalMs),
        ];

        [ImportingConstructor]
        public HeightGaugeSettingsViewModel(IHeightGauge heightGauge)
        {
            _heightGauge = heightGauge;

            Channels = new ObservableCollection<HeightChannelInfo>
            {
                new(1), new(2), new(3), new(4),
            };

            var config = _heightGauge.GetConfig();
            _config.Ip = config.Ip;
            _config.Port = config.Port;
            _config.TimeoutMs = config.TimeoutMs;
            _config.PollIntervalMs = config.PollIntervalMs;
        }

        public string SettingsPageName => "测高仪";

        public string SettingsPagePath => "设备配置";

        // ========== 配置属性 ==========

        public string Ip
        {
            get => _config.Ip;
            set
            {
                if (_config.Ip == value) return;
                _config.Ip = value;
                NotifyOfPropertyChange();
            }
        }

        public int Port
        {
            get => _config.Port;
            set
            {
                if (_config.Port == value) return;
                _config.Port = value;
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

        public int PollIntervalMs
        {
            get => _config.PollIntervalMs;
            set
            {
                if (_config.PollIntervalMs == value) return;
                _config.PollIntervalMs = value;
                NotifyOfPropertyChange();
            }
        }

        // ========== 连接状态 ==========

        public bool IsConnected => _heightGauge.IsConnected;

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

        // ========== 操作 ==========

        public async Task ReconnectAsync()
        {
            IsBusy = true;
            StatusMessage = "正在重连...";
            try
            {
                if (_isModify)
                {
                    await _heightGauge.SaveConfigAsync(_config);
                    _isModify = false;
                }
                var result = await _heightGauge.ReConnectAsync();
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
                await _heightGauge.SaveConfigAsync(_config);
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

        // ========== 通道测量（订阅后台轮询事件实时刷新） ==========

        public ObservableCollection<HeightChannelInfo> Channels { get; }

        private void OnHeightDataChanged(object? sender, HeightDataChangedEventArgs e)
        {
            for (int i = 0; i < Channels.Count && i < e.Heights.Count; i++)
            {
                if (double.TryParse(e.Heights[i], out var value))
                    Channels[i].Height = value; // 与手柄界面一致，直接显示设备返回的原始值（mm）
            }
        }

        // ========== 生命周期（每次切换 Tab 时视图被创建/销毁） ==========

        protected override void OnViewAttached(object view, object context)
        {
            base.OnViewAttached(view, context);

            _heightGauge.DataChanged += OnHeightDataChanged;

            if (view is FrameworkElement fe)
                fe.Unloaded += OnViewUnloaded;
        }

        private void OnViewUnloaded(object? sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe)
                fe.Unloaded -= OnViewUnloaded;

            _heightGauge.DataChanged -= OnHeightDataChanged;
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
            if(!_isModify) return;
            _ = SaveAsync();
        }
    }

    // ========== 通道信息 ==========

    public class HeightChannelInfo : PropertyChangedBase
    {
        public HeightChannelInfo(int number)
        {
            Number = number;
        }

        public int Number { get; }

        public double Height
        {
            get;
            set => Set(ref field, value);
        }
    }
}
