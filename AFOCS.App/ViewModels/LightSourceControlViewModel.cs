using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using AFOCS.App.Services;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Services;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

public interface ILightSourceControlTool : ITool;

/// <summary>
/// 光源控制工具：打开/关闭功率计的光源通道。
/// 打开单个通道时会先关闭其它所有通道；另有「全部打开」「全部关闭」按钮。
/// </summary>
[Export]
[Export(typeof(ILightSourceControlTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
public class LightSourceControlViewModel : Tool, ILightSourceControlTool
{
    private readonly IConfigService _configService;
    private readonly IEnumerable<IOpticalPowerMeter> _meters;
    private readonly IToastService _toastService;

    [ImportingConstructor]
    public LightSourceControlViewModel(
        IConfigService configService,
        [ImportMany] IEnumerable<IOpticalPowerMeter> meters,
        IToastService toastService)
    {
        _configService = configService;
        _meters = meters;
        _toastService = toastService;
        _ = ReloadAsync();
    }

    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 360;
    public override double PreferredHeight => 420;
    public override string DisplayName => "光源控制";

    private int _selectedWorkPosIndex;
    public int SelectedWorkPosIndex
    {
        get => _selectedWorkPosIndex;
        set
        {
            if (Set(ref _selectedWorkPosIndex, value))
                _ = ReloadAsync();
        }
    }

    private WorkPos SelectedWorkPos => _selectedWorkPosIndex == 1 ? WorkPos.Right : WorkPos.Left;

    public ObservableCollection<LightSourceChannelItem> Channels { get; } = [];

    private IOpticalPowerMeter? CurrentMeter =>
        _meters.FirstOrDefault(m => m.WorkPos == SelectedWorkPos);

    private Type ConfigType => SelectedWorkPos == WorkPos.Left
        ? typeof(JumperOffsetConfigLeft)
        : typeof(JumperOffsetConfigRight);

    /// <summary>重新加载当前工位的光源通道并刷新状态</summary>
    private async Task ReloadAsync()
    {
        Channels.Clear();

        var loaded = await _configService.LoadAsync(ConfigType);
        if (loaded is not JumperOffsetConfig config || config.Slots is not { Count: > 0 })
            config = new JumperOffsetConfig();

        foreach (var slot in config.Slots
            .Where(s => s.SlotType == OpticalChannelType.LightSource)
            .OrderBy(s => s.SlotNumber))
        {
            foreach (var ch in (slot.Channels ?? []).OrderBy(c => c.ChannelNumber))
                Channels.Add(new LightSourceChannelItem(this, slot.SlotNumber, ch.ChannelNumber));
        }

        await RefreshStatusAsync();
    }

    /// <summary>查询所有通道的当前开关状态</summary>
    public async Task RefreshStatusAsync()
    {
        var meter = CurrentMeter;
        if (meter == null)
        {
            _toastService.ShowWarning("未找到当前工位的功率计");
            return;
        }

        foreach (var item in Channels)
        {
            var result = await meter.GetOsStatusAsync(item.Slot, item.Channel);
            if (result.IsSuccess)
                item.IsOn = result.Data;
        }
    }

    /// <summary>打开单个通道：先关闭所有其它通道，再打开该通道</summary>
    public async Task OpenAsync(LightSourceChannelItem item)
    {
        var meter = CurrentMeter;
        if (meter == null)
        {
            _toastService.ShowWarning("未找到当前工位的功率计");
            return;
        }

        foreach (var ch in Channels)
        {
            if (ch == item) continue;

            var close = await meter.SetOsStatusAsync(ch.Slot, ch.Channel, 0);
            if (!close.IsSuccess)
            {
                _toastService.ShowError($"关闭光源失败(槽位{ch.Slot} 通道{ch.Channel}): {close.Message}");
                return;
            }
        }

        var open = await meter.SetOsStatusAsync(item.Slot, item.Channel, 1);
        if (!open.IsSuccess)
        {
            _toastService.ShowError($"打开光源失败(槽位{item.Slot} 通道{item.Channel}): {open.Message}");
            return;
        }

        await RefreshStatusAsync();
    }

    /// <summary>全部打开所有光源通道</summary>
    public async Task OpenAllAsync()
    {
        var meter = CurrentMeter;
        if (meter == null)
        {
            _toastService.ShowWarning("未找到当前工位的功率计");
            return;
        }

        foreach (var ch in Channels)
        {
            var open = await meter.SetOsStatusAsync(ch.Slot, ch.Channel, 1);
            if (!open.IsSuccess)
            {
                _toastService.ShowError($"打开光源失败(槽位{ch.Slot} 通道{ch.Channel}): {open.Message}");
                return;
            }
        }

        await RefreshStatusAsync();
    }

    /// <summary>全部关闭所有光源通道</summary>
    public async Task CloseAllAsync()
    {
        var meter = CurrentMeter;
        if (meter == null)
        {
            _toastService.ShowWarning("未找到当前工位的功率计");
            return;
        }

        foreach (var ch in Channels)
        {
            var close = await meter.SetOsStatusAsync(ch.Slot, ch.Channel, 0);
            if (!close.IsSuccess)
            {
                _toastService.ShowError($"关闭光源失败(槽位{ch.Slot} 通道{ch.Channel}): {close.Message}");
                return;
            }
        }

        await RefreshStatusAsync();
    }
}

/// <summary>单个光源通道项</summary>
public class LightSourceChannelItem : PropertyChangedBase
{
    private readonly LightSourceControlViewModel _owner;
    public int Slot { get; }
    public int Channel { get; }

    private bool _isOn;
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (Set(ref _isOn, value))
                NotifyOfPropertyChange(nameof(StatusText));
        }
    }

    public string Label => $"槽位 {Slot} · 通道 {Channel}";
    public string StatusText => IsOn ? "开启" : "关闭";

    public LightSourceChannelItem(LightSourceControlViewModel owner, int slot, int channel)
    {
        _owner = owner;
        Slot = slot;
        Channel = channel;
    }

    public async Task Open() => await _owner.OpenAsync(this);
}
