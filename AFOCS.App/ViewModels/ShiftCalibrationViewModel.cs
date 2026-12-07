using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.App.Services;
using AFOCS.Devices.IspBoard;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.Framework.Framework;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using Serilog;

namespace AFOCS.App.ViewModels;

public interface IShiftCalibration : IWindow;

/// <summary>
/// 开班校准窗口：读取标模 → 记录标模 → 读取新模型 → 校验偏差。
/// TX 功率 / RX 回损按插损补偿配置中的槽位类型展开读取，RSP 读取全部通道；
/// 标模值、三项最大偏差与校验历史（时间 / 各通道值 / 成功失败）按左右工位各自独立保存。
/// </summary>
[Export]
[Export(typeof(IShiftCalibration))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class ShiftCalibrationViewModel : WindowBase, IShiftCalibration
{
    /// <summary>每个分项最多保留的历史条数</summary>
    private const int MaxHistoryCount = 200;

    private readonly IConfigService _configService;
    private readonly IEnumerable<IOpticalPowerMeter> _meters;
    private readonly IIspBoardDevice _ispBoard;
    private readonly IToastService _toastService;
    private readonly ILogger _logger;

    // 当前工位的校验历史（与配置同步）
    private List<ShiftCalibrationHistoryEntry> _txHistory = [];
    private List<ShiftCalibrationHistoryEntry> _rxHistory = [];
    private List<ShiftCalibrationHistoryEntry> _rspHistory = [];
    private DateTime? _lastSuccessTime;

    private int _reloadVersion;

    [ImportingConstructor]
    public ShiftCalibrationViewModel(
        IConfigService configService,
        [ImportMany] IEnumerable<IOpticalPowerMeter> meters,
        IIspBoardDevice ispBoard,
        IToastService toastService,
        ILogger logger)
    {
        _configService = configService;
        _meters = meters;
        _ispBoard = ispBoard;
        _toastService = toastService;
        _logger = logger;

        Sections = new ObservableCollection<CalibrationSectionViewModel>
        {
            TxSection,
            RxSection,
            RspSection,
        };

        foreach (var section in Sections)
        {
            section.ReadHandler = ReadSectionAsync;
            section.RecordHandler = RecordSectionAsync;
        }

        _ = ReloadAsync();
    }

    public override string DisplayName => "开班校准";

    // ===== 分段 =====

    public CalibrationSectionViewModel TxSection { get; } =
        new("TX 功率", ShiftCalibrationMeasureType.TxPower);

    public CalibrationSectionViewModel RxSection { get; } =
        new("RX 回损", ShiftCalibrationMeasureType.RxReturnLoss);

    public CalibrationSectionViewModel RspSection { get; } =
        new("RSP", ShiftCalibrationMeasureType.Rsp);

    public ObservableCollection<CalibrationSectionViewModel> Sections { get; }

    // ===== 工位 =====

    private WorkPos _selectedStation = WorkPos.Left;
    public WorkPos SelectedStation
    {
        get => _selectedStation;
        set
        {
            if (Set(ref _selectedStation, value))
                _ = ReloadAsync();
        }
    }

    // ===== 跳线 =====

    private CalibrationJumper _selectedJumper = CalibrationJumper.Jumper1;
    public CalibrationJumper SelectedJumper
    {
        get => _selectedJumper;
        set
        {
            if (Set(ref _selectedJumper, value))
                _ = ReloadAsync();
        }
    }

    // ===== 状态 =====

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set => Set(ref _isBusy, value);
    }

    private string _statusMessage = "就绪";
    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    private bool _isCalibrated;
    public bool IsCalibrated
    {
        get => _isCalibrated;
        private set
        {
            if (Set(ref _isCalibrated, value))
                NotifyOfPropertyChange(nameof(CalibrationStateText));
        }
    }

    public string CalibrationStateText => IsCalibrated ? "标模已录入" : "标模未录入";

    public string LastSuccessTimeText =>
        _lastSuccessTime is { } t ? t.ToString("yyyy/M/d HH:mm:ss.fff") : "—";

    // ===== 有效期 =====

    private double _validityHours = 8;
    /// <summary>开班校准有效期（小时）：超过上一次成功校验时间该时长即视为过期。0 或负数表示不限制。</summary>
    public double ValidityHours
    {
        get => _validityHours;
        set => Set(ref _validityHours, value);
    }

    private IOpticalPowerMeter? CurrentMeter => _meters.FirstOrDefault(m => m.WorkPos == SelectedStation);

    private Type JumperConfigType => SelectedStation == WorkPos.Right
        ? typeof(JumperOffsetConfigRight)
        : typeof(JumperOffsetConfigLeft);

    private bool IsFullyRecorded =>
        Sections.All(s => s.Channels.Count == 0 || s.Channels.All(c => c.HasStandard));

    // ===== 载入 =====

    private async Task ReloadAsync()
    {
        int version = ++_reloadVersion;
        var station = SelectedStation;

        var config = await _configService.LoadAsync<ShiftCalibrationConfig>() ?? new ShiftCalibrationConfig();
        var jumper = await LoadJumperAsync(station);
        if (version != _reloadVersion)
            return;

        var stationConfig = config.GetStation(station);
        var jumperConfig = stationConfig.GetJumper((int)SelectedJumper);

        BuildOpticalSection(TxSection, jumper, OpticalChannelType.TXPower, jumperConfig.TxReadings);
        BuildOpticalSection(RxSection, jumper, OpticalChannelType.RXReturnLoss, jumperConfig.RxReadings);
        BuildRspSection(RspSection, jumper, jumperConfig.RspReadings);

        TxSection.MaxDeviation = stationConfig.TxMaxDeviation;
        RxSection.MaxDeviation = stationConfig.RxMaxDeviation;
        RspSection.MaxDeviation = stationConfig.RspMaxDeviation;

        _txHistory = jumperConfig.TxHistory ?? [];
        _rxHistory = jumperConfig.RxHistory ?? [];
        _rspHistory = jumperConfig.RspHistory ?? [];
        _lastSuccessTime = jumperConfig.LastSuccessTime;
        ValidityHours = config.ValidityHours;
        NotifyOfPropertyChange(nameof(LastSuccessTimeText));

        RefreshHistory();
        IsCalibrated = IsFullyRecorded;
        StatusMessage = IsCalibrated
            ? $"已加载{station.GetDescription()}标模"
            : $"{station.GetDescription()}尚未录入标模";
    }

    private async Task<JumperOffsetConfig> LoadJumperAsync(WorkPos station)
    {
        var type = station == WorkPos.Right ? typeof(JumperOffsetConfigRight) : typeof(JumperOffsetConfigLeft);
        var loaded = await _configService.LoadAsync(type);
        return loaded as JumperOffsetConfig ?? new JumperOffsetConfig();
    }

    private void BuildOpticalSection(
        CalibrationSectionViewModel section,
        JumperOffsetConfig jumper,
        OpticalChannelType type,
        List<OpticalCalibrationReading> standards)
    {
        var std = standards ?? [];
        section.Clear();

        var keys = new List<(int Slot, int Channel)>();
        foreach (var slot in jumper.Slots.Where(s => s.SlotType == type).OrderBy(s => s.SlotNumber))
            foreach (var ch in (slot.Channels ?? []).OrderBy(c => c.ChannelNumber))
                keys.Add((slot.SlotNumber, ch.ChannelNumber));

        // 配置变更后历史标模中仍存在、但当前配置未列出的通道也保留，避免标模丢失
        foreach (var s in std)
            if (!keys.Any(k => k.Slot == s.Slot && k.Channel == s.Channel))
                keys.Add((s.Slot, s.Channel));

        for (int i = 0; i < keys.Count; i++)
        {
            var (slot, channel) = keys[i];
            var row = new CalibrationChannelRow($"CH{i + 1}", slot, channel);

            var s = std.FirstOrDefault(x => x.Slot == slot && x.Channel == channel);
            if (s != null)
                row.SetStandard(s.Value);

            section.AddChannel(row);
        }
    }

    private void BuildRspSection(
        CalibrationSectionViewModel section,
        JumperOffsetConfig jumper,
        List<RspCalibrationReading> standards)
    {
        var std = standards ?? [];
        section.Clear();

        int count = jumper.Slots
            .Where(s => s.SlotType == OpticalChannelType.LightSource)
            .Sum(s => (s.Channels ?? []).Count);
        count = Math.Max(count, std.Count);

        for (int i = 0; i < count; i++)
        {
            var row = new CalibrationChannelRow($"CH{i + 1}", null, i);

            var s = std.FirstOrDefault(x => x.Channel == i);
            if (s != null)
                row.SetStandard(s.Value);

            section.AddChannel(row);
        }
    }

    // ===== 操作 =====

    /// <summary>读取单个分项的当前值（按钮在对应面板上）：TX 功率 / RX 回损 / RSP 各自独立读取。</summary>
    public async Task ReadSectionAsync(CalibrationSectionViewModel section)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            switch (section.MeasureType)
            {
                case ShiftCalibrationMeasureType.TxPower:
                    ApplyOptical(section, await ReadOpticalAsync(OpticalChannelType.TXPower));
                    break;
                case ShiftCalibrationMeasureType.RxReturnLoss:
                    ApplyOptical(section, await ReadOpticalAsync(OpticalChannelType.RXReturnLoss));
                    break;
                default:
                    ApplyRsp(section, await ReadRspAsync());
                    break;
            }

            StatusMessage = $"{section.Title} 已读取当前数值";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, $"读取{section.Title}失败");
            StatusMessage = $"读取失败: {ex.Message}";
            _toastService.ShowError($"读取失败: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>全部读取：读取 TX 功率 / RX 回损 / RSP 三个分项的当前值。</summary>
    public async Task ReadAllAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var tx = await ReadOpticalAsync(OpticalChannelType.TXPower);
            var rx = await ReadOpticalAsync(OpticalChannelType.RXReturnLoss);
            var rsp = await ReadRspAsync();

            ApplyOptical(TxSection, tx);
            ApplyOptical(RxSection, rx);
            ApplyRsp(RspSection, rsp);

            StatusMessage = "已读取全部当前数值";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "全部读取失败");
            StatusMessage = $"读取失败: {ex.Message}";
            _toastService.ShowError($"读取失败: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>记录单个分项的标模值（把当前读数记为标模）。</summary>
    public Task RecordSectionAsync(CalibrationSectionViewModel section)
    {
        if (IsBusy)
            return Task.CompletedTask;

        int count = 0;
        foreach (var row in section.Channels)
            if (row.HasCurrent)
            {
                row.Record();
                count++;
            }

        if (count == 0)
        {
            _toastService.ShowWarning("请先读取或手工输入当前数值");
            StatusMessage = "没有可记录的数据，请先读取或输入";
            return Task.CompletedTask;
        }

        IsCalibrated = IsFullyRecorded;
        StatusMessage = $"{section.Title} 已记录 {count} 个通道的标模值，点击保存生效";
        _toastService.ShowInfo($"{section.Title} 已记录 {count} 个通道的标模值");
        return Task.CompletedTask;
    }

    /// <summary>全部记录：把当前读数记录为标模值（支持读取或手工输入）。</summary>
    public Task RecordAllAsync()
    {
        if (IsBusy)
            return Task.CompletedTask;

        int count = 0;
        foreach (var section in Sections)
            foreach (var row in section.Channels)
                if (row.HasCurrent)
                {
                    row.Record();
                    count++;
                }

        if (count == 0)
        {
            _toastService.ShowWarning("请先读取或手工输入当前数值");
            StatusMessage = "没有可记录的数据，请先读取或输入";
            return Task.CompletedTask;
        }

        IsCalibrated = IsFullyRecorded;
        StatusMessage = $"已记录 {count} 个通道的标模值，点击保存生效";
        _toastService.ShowInfo($"已记录 {count} 个通道的标模值");
        return Task.CompletedTask;
    }

    /// <summary>校验：当前读数与标模逐通道求偏差，任一通道超过对应分项阈值即判定失败，并记录历史。</summary>
    public async Task CalibrateAsync()
    {
        if (IsBusy) return;
        if (!IsFullyRecorded)
        {
            _toastService.ShowWarning("请先录入标模（存在未记录标模的通道）");
            return;
        }
        if (Sections.Any(s => s.Channels.Count > 0 && s.Channels.Any(c => !c.HasCurrent)))
        {
            _toastService.ShowWarning("请先读取或手工输入当前数值");
            return;
        }

        IsBusy = true;
        try
        {
            var now = DateTime.Now;
            var failures = new List<string>();
            var results = new Dictionary<CalibrationSectionViewModel, bool>();

            foreach (var section in Sections)
            {
                var sectionFailures = CompareSection(section);
                results[section] = sectionFailures.Count == 0;
                failures.AddRange(sectionFailures);
            }

            AppendHistory(now, results);

            if (results.Values.All(ok => ok))
            {
                _lastSuccessTime = now;
                NotifyOfPropertyChange(nameof(LastSuccessTimeText));
            }

            RefreshHistory();

            bool saved = await SaveStationAsync();
            if (!saved)
            {
                StatusMessage = "校验完成，但结果保存失败";
                _toastService.ShowError("校验结果保存失败");
                return;
            }

            if (failures.Count > 0)
            {
                StatusMessage = "校验失败";
                _toastService.ShowError("校验失败：\n" + string.Join("\n", failures.Take(10)));
            }
            else
            {
                StatusMessage = $"{SelectedStation.GetDescription()}校验成功";
                _toastService.ShowInfo($"{SelectedStation.GetDescription()}校验成功");
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "开班校验失败");
            StatusMessage = $"校验失败: {ex.Message}";
            _toastService.ShowError($"校验失败: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>保存：持久化标模值、最大偏差、校验历史与成功校验时间。</summary>
    public async Task SaveAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            bool saved = await SaveStationAsync();
            IsCalibrated = IsFullyRecorded;
            StatusMessage = saved ? "已保存" : "保存失败";
            if (saved)
                _toastService.ShowInfo($"{SelectedStation.GetDescription()}开班校准配置已保存");
            else
                _toastService.ShowError("保存失败");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "保存开班校准配置失败");
            StatusMessage = $"保存失败: {ex.Message}";
            _toastService.ShowError($"保存失败: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ===== 读取 =====

    private async Task<List<OpticalCalibrationReading>> ReadOpticalAsync(OpticalChannelType type)
    {
        var meter = CurrentMeter ?? throw new InvalidOperationException("未找到当前工位的功率计");
        var jumper = await LoadJumperAsync(SelectedStation);

        var result = new List<OpticalCalibrationReading>();
        bool wasMonitoring = meter.IsMonitoring;
        if (wasMonitoring)
            meter.StopMonitoring();
        try
        {
            foreach (var slot in jumper.Slots.Where(s => s.SlotType == type).OrderBy(s => s.SlotNumber))
            {
                foreach (var ch in (slot.Channels ?? []).OrderBy(c => c.ChannelNumber))
                {
                    var r = await meter.GetOpmPowerAsync(slot.SlotNumber, ch.ChannelNumber);
                    if (!r.IsSuccess)
                        throw new InvalidOperationException($"读取功率计失败(槽位{slot.SlotNumber} 通道{ch.ChannelNumber}): {r.Message}");

                    result.Add(new OpticalCalibrationReading
                    {
                        Slot = slot.SlotNumber,
                        Channel = ch.ChannelNumber,
                        Value = r.Data,
                    });
                }
            }
        }
        finally
        {
            if (wasMonitoring)
                await meter.StartMonitoring();
        }
        return result;
    }

    private async Task<List<RspCalibrationReading>> ReadRspAsync()
    {
        bool wasMonitoring = _ispBoard.IsMonitoring(SelectedStation);
        if (wasMonitoring)
            _ispBoard.StopMonitoring(SelectedStation);
        try
        {
            var r = await _ispBoard.ReadRspAsync(SelectedStation);
            if (!r.IsSuccess)
                throw new InvalidOperationException($"读取RSP失败: {r.Message}");

            return (r.Data ?? [])
                .OrderBy(d => d.Channel)
                .Select(d => new RspCalibrationReading { Channel = d.Channel, Value = d.RspValue })
                .ToList();
        }
        finally
        {
            if (wasMonitoring)
                await _ispBoard.StartMonitoring(SelectedStation);
        }
    }

    // ===== 保存 / 比对 / 历史 =====

    private async Task<bool> SaveStationAsync()
    {
        var config = await _configService.LoadAsync<ShiftCalibrationConfig>() ?? new ShiftCalibrationConfig();
        var station = config.GetStation(SelectedStation);
        var jumperConfig = station.GetJumper((int)SelectedJumper);

        jumperConfig.IsCalibrated = IsFullyRecorded;
        station.TxMaxDeviation = TxSection.MaxDeviation;
        station.RxMaxDeviation = RxSection.MaxDeviation;
        station.RspMaxDeviation = RspSection.MaxDeviation;
        jumperConfig.TxReadings = CollectOptical(TxSection);
        jumperConfig.RxReadings = CollectOptical(RxSection);
        jumperConfig.RspReadings = CollectRsp(RspSection);
        jumperConfig.TxHistory = _txHistory;
        jumperConfig.RxHistory = _rxHistory;
        jumperConfig.RspHistory = _rspHistory;
        jumperConfig.LastSuccessTime = _lastSuccessTime;
        config.ValidityHours = ValidityHours;

        return await _configService.SaveAsync(config);
    }

    private static List<OpticalCalibrationReading> CollectOptical(CalibrationSectionViewModel section)
        => section.Channels
            .Where(c => c.HasStandard)
            .Select(c => new OpticalCalibrationReading
            {
                Slot = c.Slot ?? 0,
                Channel = c.Channel,
                Value = c.Standard!.Value,
            })
            .ToList();

    private static List<RspCalibrationReading> CollectRsp(CalibrationSectionViewModel section)
        => section.Channels
            .Where(c => c.HasStandard)
            .Select(c => new RspCalibrationReading
            {
                Channel = c.Channel,
                Value = c.Standard!.Value,
            })
            .ToList();

    private static List<string> CompareSection(CalibrationSectionViewModel section)
    {
        var failures = new List<string>();
        foreach (var row in section.Channels)
        {
            if (!row.HasStandard || !row.HasCurrent)
                continue;

            double dev = Math.Abs(row.Current!.Value - row.Standard!.Value);
            if (dev > section.MaxDeviation)
                failures.Add($"{section.Title} {row.Label} 偏差 {dev:F3} 超过 {section.MaxDeviation}");
        }
        return failures;
    }

    private void AppendHistory(DateTime time, Dictionary<CalibrationSectionViewModel, bool> results)
    {
        AddHistory(_txHistory, TxSection, time, results[TxSection]);
        AddHistory(_rxHistory, RxSection, time, results[RxSection]);
        AddHistory(_rspHistory, RspSection, time, results[RspSection]);
    }

    private static void AddHistory(
        List<ShiftCalibrationHistoryEntry> history,
        CalibrationSectionViewModel section,
        DateTime time,
        bool success)
    {
        if (section.Channels.Count == 0)
            return;

        history.Add(new ShiftCalibrationHistoryEntry
        {
            Time = time,
            Values = section.Channels.Select(c => c.Standard ?? 0).ToList(),
            IsSuccess = success,
        });

        if (history.Count > MaxHistoryCount)
            history.RemoveRange(0, history.Count - MaxHistoryCount);
    }

    private void RefreshHistory()
    {
        FillHistory(TxSection, _txHistory);
        FillHistory(RxSection, _rxHistory);
        FillHistory(RspSection, _rspHistory);
    }

    private static void FillHistory(CalibrationSectionViewModel section, List<ShiftCalibrationHistoryEntry> history)
    {
        section.History.Clear();
        foreach (var entry in history.OrderByDescending(e => e.Time))
            section.History.Add(new CalibrationHistoryRow(entry.Time, section.ChannelLabels.Count, entry.Values, entry.IsSuccess));
    }

    // ===== 读数应用 =====

    private static void ApplyOptical(CalibrationSectionViewModel section, List<OpticalCalibrationReading> readings)
    {
        foreach (var row in section.Channels)
        {
            var r = readings.FirstOrDefault(x => x.Slot == row.Slot && x.Channel == row.Channel);
            row.SetCurrent(r?.Value);
        }
    }

    private static void ApplyRsp(CalibrationSectionViewModel section, List<RspCalibrationReading> readings)
    {
        foreach (var row in section.Channels)
        {
            var r = readings.FirstOrDefault(x => x.Channel == row.Channel);
            row.SetCurrent(r?.Value);
        }
    }
}

/// <summary>分项类型：TX 功率 / RX 回损 / RSP。</summary>
public enum ShiftCalibrationMeasureType
{
    TxPower,
    RxReturnLoss,
    Rsp,
}

/// <summary>跳线选择：跳线1 / 跳线2，用于区分当前记录/校验的跳线。</summary>
public enum CalibrationJumper
{
    [Description("跳线1")]
    Jumper1 = 0,

    [Description("跳线2")]
    Jumper2 = 1,
}

/// <summary>一个分项的界面模型：标题、最大偏差、通道卡片与校验历史。</summary>
public class CalibrationSectionViewModel : PropertyChangedBase
{
    public CalibrationSectionViewModel(string title, ShiftCalibrationMeasureType measureType)
    {
        Title = title;
        MeasureType = measureType;
    }

    public string Title { get; }

    public ShiftCalibrationMeasureType MeasureType { get; }

    public ObservableCollection<CalibrationChannelRow> Channels { get; } = [];

    public ObservableCollection<string> ChannelLabels { get; } = [];

    public ObservableCollection<CalibrationHistoryRow> History { get; } = [];

    /// <summary>面板上「读取」按钮的处理逻辑，由主 ViewModel 注入。</summary>
    public Func<CalibrationSectionViewModel, Task>? ReadHandler { get; set; }

    /// <summary>读取当前分项的数值。</summary>
    public Task ReadAsync() => ReadHandler?.Invoke(this) ?? Task.CompletedTask;

    /// <summary>面板上「记录」按钮的处理逻辑，由主 ViewModel 注入。</summary>
    public Func<CalibrationSectionViewModel, Task>? RecordHandler { get; set; }

    /// <summary>把当前分项的读数记录为标模值。</summary>
    public Task RecordAsync() => RecordHandler?.Invoke(this) ?? Task.CompletedTask;

    private double _maxDeviation = 0.5;
    public double MaxDeviation
    {
        get => _maxDeviation;
        set
        {
            if (!Set(ref _maxDeviation, value))
                return;

            foreach (var row in Channels)
                row.MaxDeviation = value;
        }
    }

    public void Clear()
    {
        Channels.Clear();
        ChannelLabels.Clear();
        History.Clear();
    }

    public void AddChannel(CalibrationChannelRow row)
    {
        row.MaxDeviation = _maxDeviation;
        Channels.Add(row);
        ChannelLabels.Add(row.Label);
    }
}

/// <summary>单个通道卡片：当前读数、标模值、偏差，支持把当前读数记录为标模。</summary>
public class CalibrationChannelRow : PropertyChangedBase
{
    public CalibrationChannelRow(string label, int? slot, int channel)
    {
        Label = label;
        Slot = slot;
        Channel = channel;
    }

    public string Label { get; }

    /// <summary>功率计槽位；RSP 通道为空</summary>
    public int? Slot { get; }

    /// <summary>TX/RX 为功率计通道号，RSP 为 0 起通道索引</summary>
    public int Channel { get; }

    private double? _standard;
    private double? _current;
    private string _currentText = string.Empty;
    private double _maxDeviation = 0.5;

    public double? Standard => _standard;

    public double? Current => _current;

    public double MaxDeviation
    {
        get => _maxDeviation;
        set
        {
            if (Set(ref _maxDeviation, value))
                NotifyOfPropertyChange(nameof(Exceeds));
        }
    }

    public bool HasStandard => _standard.HasValue;

    public bool HasCurrent => _current.HasValue;

    public string StandardText => Format(_standard);

    /// <summary>当前值文本，支持手工输入；输入非法时视为未填。</summary>
    public string CurrentText
    {
        get => _currentText;
        set
        {
            value ??= string.Empty;
            if (_currentText == value)
                return;

            _currentText = value;
            NotifyOfPropertyChange();

            _current = double.TryParse(value, out var parsed) ? parsed : null;
            NotifyOfPropertyChange(nameof(Current));
            NotifyOfPropertyChange(nameof(HasCurrent));
            NotifyOfPropertyChange(nameof(DeviationText));
            NotifyOfPropertyChange(nameof(Exceeds));
        }
    }

    public string DeviationText =>
        _standard.HasValue && _current.HasValue
            ? Math.Abs(_current.Value - _standard.Value).ToString("F4")
            : "—";

    public bool Exceeds =>
        _standard.HasValue && _current.HasValue && Math.Abs(_current.Value - _standard.Value) > _maxDeviation;

    public void SetStandard(double? value)
    {
        if (_standard == value) return;

        _standard = value;
        NotifyOfPropertyChange(nameof(Standard));
        NotifyOfPropertyChange(nameof(HasStandard));
        NotifyOfPropertyChange(nameof(StandardText));
        NotifyOfPropertyChange(nameof(DeviationText));
        NotifyOfPropertyChange(nameof(Exceeds));
    }

    public void SetCurrent(double? value)
    {
        _current = value;
        _currentText = value.HasValue ? value.Value.ToString("F4") : string.Empty;

        NotifyOfPropertyChange(nameof(Current));
        NotifyOfPropertyChange(nameof(HasCurrent));
        NotifyOfPropertyChange(nameof(CurrentText));
        NotifyOfPropertyChange(nameof(DeviationText));
        NotifyOfPropertyChange(nameof(Exceeds));
    }

    /// <summary>记录：把当前读数作为标模值。</summary>
    public void Record()
    {
        if (_current.HasValue)
            SetStandard(_current);
    }

    private static string Format(double? value) => value.HasValue ? value.Value.ToString("F4") : "—";
}

/// <summary>校验历史的一行：时间、各通道读数、结果。</summary>
public class CalibrationHistoryRow
{
    public CalibrationHistoryRow(DateTime time, int channelCount, IReadOnlyList<double> values, bool isSuccess)
    {
        TimeText = time.ToString("yyyy/M/d HH:mm:ss.fff");
        IsSuccess = isSuccess;
        Values = Enumerable.Range(0, channelCount)
            .Select(i => i < values.Count ? values[i].ToString("F4") : "—")
            .ToList();
    }

    public string TimeText { get; }

    public IReadOnlyList<string> Values { get; }

    public bool IsSuccess { get; }

    public string ResultText => IsSuccess ? "成功" : "失败";
}
