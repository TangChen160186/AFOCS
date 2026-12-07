using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Globalization;
using AFOCS.App.Services.CompensationLog;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels.Settings;

/// <summary>
/// 跳线偏移设置基类 —— 每个子类对应一个工位。
/// 用户可自行增删槽位与通道，并为每个通道设置跳线1 / 跳线2 两个 offset。
/// </summary>
public abstract class JumperOffsetSettingsViewModel : PropertyChangedBase, ISettingsEditor
{
    private readonly IConfigService _configService;
    private readonly ICompensationLogService _compensationLog;
    private readonly IOpticalPowerMeter _meter;
    private readonly Type _configType;
    private string _uiFingerprint = string.Empty;

    public ObservableCollection<JumperOffsetSlotItemViewModel> Slots { get; } = [];

    protected abstract string Name { get; }

    protected abstract string StationName { get; }

    string ISettingsEditor.SettingsPageName => Name;
    string ISettingsEditor.SettingsPagePath => "设备配置\\光功率计";

    public string StatusMessage
    {
        get;
        set => Set(ref field, value);
    } = "";

    protected JumperOffsetSettingsViewModel(
        IConfigService configService,
        ICompensationLogService compensationLog,
        Type configType,
        IOpticalPowerMeter meter)
    {
        _configService = configService;
        _compensationLog = compensationLog;
        _configType = configType;
        _meter = meter;
        Load();
    }

    private void Load()
    {
        var loaded = Task.Run(() => _configService.LoadAsync(_configType)).GetAwaiter().GetResult();
        var config = loaded as JumperOffsetConfig;

        // 无配置文件或配置为空时，回退到默认配置（槽位 3-6，通道 1-4）
        if (config is null || config.Slots is not { Count: > 0 })
            config = new JumperOffsetConfig();

        foreach (var slot in config.Slots)
            Slots.Add(JumperOffsetSlotItemViewModel.FromConfig(this, slot));

        _uiFingerprint = BuildUiFingerprint();
    }

    public void AddSlot()
    {
        var next = Slots.Count == 0 ? 1 : Slots.Max(s => s.SlotNumber) + 1;
        Slots.Add(new JumperOffsetSlotItemViewModel(this, next));
    }

    public void RemoveSlot(JumperOffsetSlotItemViewModel slot)
    {
        Slots.Remove(slot);
    }

    public void ApplyChanges()
    {
        var config = new JumperOffsetConfig
        {
            Slots = Slots.Select(s => s.ToConfig()).ToList(),
        };

        _ = _meter.SaveJumperConfigAsync(config);

        var newFingerprint = BuildUiFingerprint();
        if (newFingerprint == _uiFingerprint)
        {
            StatusMessage = "已保存（无修改）";
            return;
        }

        var result = _compensationLog.Write(new CompensationLogData
        {
            Title = $"{Name}修改日志",
            Station = StationName,
            Rows = BuildLogRows(),
        });
        StatusMessage = result.Message;
        _uiFingerprint = newFingerprint;
    }

    private IReadOnlyList<CompensationLogRow> BuildLogRows()
    {
        var rows = new List<CompensationLogRow>();
        foreach (var slot in Slots)
        {
            foreach (var ch in slot.Channels)
            {
                var prefix = $"槽位{slot.SlotNumber} 通道{ch.ChannelNumber}";
                rows.Add(new CompensationLogRow($"{prefix} 光开关组", ch.OpticalSwitchGroup.ToString(CultureInfo.InvariantCulture)));
                if (!ch.IsLightSource)
                    rows.Add(new CompensationLogRow($"{prefix} 产品发光功率(dBm)", ch.ProductPower.ToString(CultureInfo.InvariantCulture)));
                rows.Add(new CompensationLogRow($"{prefix} 跳线1功率(dBm)", ch.Jumper1Power.ToString(CultureInfo.InvariantCulture)));
                rows.Add(new CompensationLogRow($"{prefix} 跳线2功率(dBm)", ch.Jumper2Power.ToString(CultureInfo.InvariantCulture)));
            }
        }
        return rows;
    }

    private string BuildUiFingerprint()
    {
        return string.Join("|", Slots.Select(slot =>
            $"{slot.SlotNumber}:{slot.TypeIndex}:" +
            string.Join(";", slot.Channels.Select(ch =>
                $"{ch.ChannelNumber},{ch.OpticalSwitchGroup}," +
                $"{ch.ProductPower.ToString(CultureInfo.InvariantCulture)}," +
                $"{ch.Jumper1Power.ToString(CultureInfo.InvariantCulture)}," +
                $"{ch.Jumper2Power.ToString(CultureInfo.InvariantCulture)}"))));
    }
}

// ====================================================================
// 两个工位子类
// ====================================================================

[Export]
[Export(typeof(ISettingsEditor))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[method: ImportingConstructor]
public class JumperOffsetLeftSettingsViewModel(
    IConfigService configService,
    ICompensationLogService compensationLog,
    OpticalPowerMeterLeft meter) : JumperOffsetSettingsViewModel(configService, compensationLog, typeof(JumperOffsetConfigLeft), meter)
{
    protected override string Name => "左工位差损补偿";

    protected override string StationName => "左工位";
}

[Export]
[Export(typeof(ISettingsEditor))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[method: ImportingConstructor]
public class JumperOffsetRightSettingsViewModel(
    IConfigService configService,
    ICompensationLogService compensationLog,
    OpticalPowerMeterRight meter) : JumperOffsetSettingsViewModel(configService, compensationLog, typeof(JumperOffsetConfigRight), meter)
{
    protected override string Name => "右工位差损补偿";

    protected override string StationName => "右工位";
}

// ====================================================================
// 槽位 / 通道 可编辑项
// ====================================================================

public class JumperOffsetSlotItemViewModel(JumperOffsetSettingsViewModel owner, int slotNumber, int typeIndex = 0) : PropertyChangedBase
{
    public int SlotNumber
    {
        get;
        set => Set(ref field, value);
    } = slotNumber;

    /// <summary>槽位类型索引：0=TX，1=RX，2=光源</summary>
    public int TypeIndex
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                foreach (var ch in Channels)
                    ch.NotifyOfPropertyChange(nameof(JumperOffsetChannelItemViewModel.IsLightSource));
            }
        }
    } = typeIndex;

    public ObservableCollection<JumperOffsetChannelItemViewModel> Channels { get; } = [];

    public void AddChannel()
    {
        var next = Channels.Count == 0 ? 1 : Channels.Max(c => c.ChannelNumber) + 1;
        Channels.Add(new JumperOffsetChannelItemViewModel(this, next));
    }

    public void RemoveChannel(JumperOffsetChannelItemViewModel channel)
    {
        Channels.Remove(channel);
    }

    public void Remove() => owner.RemoveSlot(this);

    public JumperOffsetSlotConfig ToConfig() => new()
    {
        SlotNumber = SlotNumber,
        SlotType = (OpticalChannelType)TypeIndex,
        Channels = Channels.Select(c => c.ToConfig()).ToList(),
    };

    public static JumperOffsetSlotItemViewModel FromConfig(JumperOffsetSettingsViewModel owner, JumperOffsetSlotConfig cfg)
    {
        var slot = new JumperOffsetSlotItemViewModel(owner, cfg.SlotNumber, (int)cfg.SlotType);
        foreach (var ch in cfg.Channels ?? [])
            slot.Channels.Add(JumperOffsetChannelItemViewModel.FromConfig(slot, ch));
        return slot;
    }
}

public class JumperOffsetChannelItemViewModel(
    JumperOffsetSlotItemViewModel owner,
    int channelNumber,
    double productPower = 0,
    double jumper1Power = 0,
    double jumper2Power = 0,
    int opticalSwitchGroup = 0) : PropertyChangedBase
{
    public int ChannelNumber
    {
        get;
        set => Set(ref field, value);
    } = channelNumber;

    /// <summary>所属槽位是否为光源（光源槽位不显示产品发光功率）</summary>
    public bool IsLightSource => owner.TypeIndex == (int)OpticalChannelType.LightSource;

    public int OpticalSwitchGroup
    {
        get;
        set => Set(ref field, value);
    } = opticalSwitchGroup;

    public double ProductPower
    {
        get;
        set => Set(ref field, value);
    } = productPower;

    public double Jumper1Power
    {
        get;
        set => Set(ref field, value);
    } = jumper1Power;

    public double Jumper2Power
    {
        get;
        set => Set(ref field, value);
    } = jumper2Power;

    public void Remove() => owner.RemoveChannel(this);

    public JumperOffsetChannelConfig ToConfig()
    {
        bool light = owner.TypeIndex == (int)OpticalChannelType.LightSource;
        return new JumperOffsetChannelConfig
        {
            ChannelNumber = ChannelNumber,
            OpticalSwitchGroup = OpticalSwitchGroup,
            ProductPower = ProductPower,
            Jumper1Power = light ? DbToMw(Jumper1Power) : Jumper1Power,
            Jumper2Power = light ? DbToMw(Jumper2Power) : Jumper2Power,
        };
    }

    public static JumperOffsetChannelItemViewModel FromConfig(JumperOffsetSlotItemViewModel owner, JumperOffsetChannelConfig cfg)
    {
        bool light = owner.TypeIndex == (int)OpticalChannelType.LightSource;
        return new(
            owner,
            cfg.ChannelNumber,
            cfg.ProductPower,
            light ? MwToDb(cfg.Jumper1Power) : cfg.Jumper1Power,
            light ? MwToDb(cfg.Jumper2Power) : cfg.Jumper2Power,
            cfg.OpticalSwitchGroup);
    }

    /// <summary>dBm → mW：P(mW) = 10^(dBm/10)</summary>
    private static double DbToMw(double dbm) => Math.Pow(10, dbm / 10.0);

    /// <summary>mW → dBm：dBm = 10 * log10(P/mW)，非正值视为未设置返回 0</summary>
    private static double MwToDb(double mw) => mw > 0 ? 10 * Math.Log10(mw) : 0;
}