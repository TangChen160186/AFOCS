using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.App.Nodes.Coupling;
using AFOCS.App.Services;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.Devices.IspBoard;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

/// <summary>复耦弹窗的用户操作结果</summary>
public enum CompositeCouplingDialogResult
{
    /// <summary>点击「继续执行」：关闭弹窗并继续当前流程</summary>
    Continue,

    /// <summary>点击「抛料」：取消当前流程并执行抛料流程</summary>
    Discard,

    /// <summary>直接关闭窗口（右上角 X）：取消当前流程</summary>
    Closed,
}

/// <summary>
/// 复合耦合节点的模态弹窗：显示当前工位的耦合轴手柄（耦合旋转轴 + 雅克贝斯耦合直线轴），
/// 底部提供「继续执行」与「抛料」两个按钮，直接关闭窗口则取消流程。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class CompositeCouplingDialogViewModel : Screen
{
    private readonly IBusAxisDevice _busAxisDevice;
    private readonly IToastService _toastService;
    private readonly IIspBoardDevice _ispBoard;
    private readonly IEventAggregator _eventAggregator;
    private readonly Dictionary<string, IAkribisMotion> _akribisInstances = [];
    private readonly IOpticalPowerMeter[] _meters;

    private WorkPos _station;
    /// <summary>当前工位（由复耦节点在打开弹窗前设置）</summary>
    public WorkPos Station
    {
        get => _station;
        set
        {
            _station = value;
            DisplayName = value == WorkPos.Left ? "复合耦合 - 左工位" : "复合耦合 - 右工位";
        }
    }

    /// <summary>用户操作结果（弹窗关闭后由复耦节点读取）</summary>
    public CompositeCouplingDialogResult Result { get; private set; } = CompositeCouplingDialogResult.Closed;

    /// <summary>是否已点击底部按钮（用于区分「主动选择」与「右上角直接关闭」）</summary>
    private bool _decisionMade;

    // ========== 单轴耦合（由复耦节点传入，仅当配置为 Rx/Tx 时启用） ==========

    private SingleAxisCouplingMode _singleAxisCouplingSource = SingleAxisCouplingMode.None;
    /// <summary>单轴耦合模式：Rx / Tx 显示「单轴耦合」按钮，None 隐藏</summary>
    public SingleAxisCouplingMode SingleAxisCouplingSource
    {
        get => _singleAxisCouplingSource;
        set
        {
            _singleAxisCouplingSource = value;
            NotifyOfPropertyChange(nameof(HasSingleAxisCoupling));
        }
    }

    /// <summary>是否配置为 RX/TX 单轴耦合（决定「单轴耦合」按钮可见性）</summary>
    public bool HasSingleAxisCoupling => SingleAxisCouplingSource != SingleAxisCouplingMode.None;

    // 单轴耦合扫描参数（由复耦节点从属性面板配置传入）
    public EAxis CouplingAxis { get; set; } = EAxis.CouplingLY;
    public int Channel1 { get; set; }
    public int Channel2 { get; set; } = 3;
    public string SendChannels { get; set; } = string.Empty;
    public int NegativeLengthPulse { get; set; } = 10240;
    public int PositiveLengthPulse { get; set; } = 10240;
    public int StepPulse { get; set; } = 1024;
    public int Speed { get; set; }
    public int DelayMs { get; set; } = 18;
    public double GapUm { get; set; } = 200;

    /// <summary>TX功率耦合读取的功率计槽号（逗号分隔，如 5,6）</summary>
    public string Slots { get; set; } = "5,6";

    private const double PulsePerUm = 204.8;

    // ========== 步长 ==========

    public double RotationJogStep
    {
        get;
        set => Set(ref field, value);
    } = 0.5;

    public int AkribisJogStep
    {
        get;
        set => Set(ref field, value);
    } = 100000;

    // ========== 位置显示字段 ==========

    private double _lx, _ly, _lz;             // L 侧耦合旋转（总线）
    public string LeftRotPosXText => $"θX:{_lx:F1}";
    public string LeftRotPosYText => $"θY:{_ly:F1}";
    public string LeftRotPosZText => $"θZ:{_lz:F1}";
    public bool HasLeftRotPos => !double.IsNaN(_lx);

    private double _rx, _ry, _rz;             // R 侧耦合旋转（总线）
    public string RightRotPosXText => $"θX:{_rx:F1}";
    public string RightRotPosYText => $"θY:{_ry:F1}";
    public string RightRotPosZText => $"θZ:{_rz:F1}";
    public bool HasRightRotPos => !double.IsNaN(_rx);

    private int _aklx, _akly, _aklz;          // 雅克贝斯 L 耦合直线
    public string AkribisLPosXText => $"X:{_aklx}";
    public string AkribisLPosYText => $"Y:{_akly}";
    public string AkribisLPosZText => $"Z:{_aklz}";
    public bool HasAkribisLPos => _akribisInstances.ContainsKey(AkribisLName);

    private int _akrx, _akry, _akrz;          // 雅克贝斯 R 耦合直线
    public string AkribisRPosXText => $"X:{_akrx}";
    public string AkribisRPosYText => $"Y:{_akry}";
    public string AkribisRPosZText => $"Z:{_akrz}";
    public bool HasAkribisRPos => _akribisInstances.ContainsKey(AkribisRName);

    public string AkribisLDisplay =>
        Station == WorkPos.Left ? "左工位 - L耦合" : "右工位 - L耦合";

    public string AkribisRDisplay =>
        Station == WorkPos.Left ? "左工位 - R耦合" : "右工位 - R耦合";

    // ========== 状态 ==========

    public string StatusText
    {
        get;
        set => Set(ref field, value);
    } = "就绪";

    public bool IsBusy
    {
        get;
        set
        {
            if (Set(ref field, value))
                NotifyOfPropertyChange(nameof(CanJog));
        }
    }

    /// <summary>运动未完成前禁用所有运动按钮，防止误操作</summary>
    public bool CanJog => !IsBusy;

    // ========== 构造 & 事件订阅 ==========

    [ImportingConstructor]
    public CompositeCouplingDialogViewModel(
        IBusAxisDevice busAxisDevice,
        IToastService toastService,
        IIspBoardDevice ispBoard,
        IEventAggregator eventAggregator,
        [ImportMany] IEnumerable<IAkribisMotion> akribisMotions,
        [ImportMany] IEnumerable<IOpticalPowerMeter> meters)
    {
        _busAxisDevice = busAxisDevice;
        _toastService = toastService;
        _ispBoard = ispBoard;
        _eventAggregator = eventAggregator;
        _meters = meters.ToArray();

        foreach (var motion in akribisMotions)
        {
            var name = motion.GetType().Name;
            _akribisInstances[name] = motion;
        }
    }

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        foreach (var motion in _akribisInstances.Values)
            motion.PositionChanged += OnAkribisPositionChanged;

        _busAxisDevice.AxisStateChanged += OnBusAxisStateChanged;

        ReadInitialPositions();
        return base.OnInitializedAsync(cancellationToken);
    }

    protected override Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            foreach (var motion in _akribisInstances.Values)
                motion.PositionChanged -= OnAkribisPositionChanged;

            _busAxisDevice.AxisStateChanged -= OnBusAxisStateChanged;

            // 未点击任何按钮而关闭窗口（右上角 X）→ 视为取消流程
            if (!_decisionMade)
                Result = CompositeCouplingDialogResult.Closed;
        }

        return base.OnDeactivateAsync(close, cancellationToken);
    }

    private void ReadInitialPositions()
    {
        if (_akribisInstances.TryGetValue(AkribisLName, out var mL))
            (_aklx, _akly, _aklz) = (mL.PositionX, mL.PositionY, mL.PositionZ);
        if (_akribisInstances.TryGetValue(AkribisRName, out var mR))
            (_akrx, _akry, _akrz) = (mR.PositionX, mR.PositionY, mR.PositionZ);
    }

    // ========== 总线轴位置事件 ==========

    private void OnBusAxisStateChanged(object? sender, BusAxisStateChangedEventArgs e)
    {
        // 只处理匹配当前工位的事件
        var isRightStation = (int)e.BusAxisId >= 10;
        if (isRightStation != (Station == WorkPos.Right))
            return;

        switch ((EAxis)((int)e.BusAxisId % 10))
        {
            case EAxis.CouplingLThetaX: _lx = e.Position; break;
            case EAxis.CouplingLThetaY: _ly = e.Position; break;
            case EAxis.CouplingLThetaZ: _lz = e.Position; break;
            case EAxis.CouplingRThetaX: _rx = e.Position; break;
            case EAxis.CouplingRThetaY: _ry = e.Position; break;
            case EAxis.CouplingRThetaZ: _rz = e.Position; break;
            default: return;
        }

        Execute.OnUIThreadAsync(() => RefreshAllDisplay());
    }

    // ========== 雅克贝斯位置事件 ==========

    private void OnAkribisPositionChanged(object? sender, AkribisPositionChangedEventArgs e)
    {
        if (sender is not IAkribisMotion motion)
            return;
        var name = motion.GetType().Name;

        if (name == AkribisLName)
            (_aklx, _akly, _aklz) = (e.X, e.Y, e.Z);
        else if (name == AkribisRName)
            (_akrx, _akry, _akrz) = (e.X, e.Y, e.Z);
        else
            return;

        Execute.OnUIThreadAsync(() => RefreshAllDisplay());
    }

    private Task RefreshAllDisplay()
    {
        NotifyOfPropertyChange(nameof(LeftRotPosXText));
        NotifyOfPropertyChange(nameof(LeftRotPosYText));
        NotifyOfPropertyChange(nameof(LeftRotPosZText));
        NotifyOfPropertyChange(nameof(HasLeftRotPos));
        NotifyOfPropertyChange(nameof(RightRotPosXText));
        NotifyOfPropertyChange(nameof(RightRotPosYText));
        NotifyOfPropertyChange(nameof(RightRotPosZText));
        NotifyOfPropertyChange(nameof(HasRightRotPos));
        NotifyOfPropertyChange(nameof(AkribisLPosXText));
        NotifyOfPropertyChange(nameof(AkribisLPosYText));
        NotifyOfPropertyChange(nameof(AkribisLPosZText));
        NotifyOfPropertyChange(nameof(HasAkribisLPos));
        NotifyOfPropertyChange(nameof(AkribisRPosXText));
        NotifyOfPropertyChange(nameof(AkribisRPosYText));
        NotifyOfPropertyChange(nameof(AkribisRPosZText));
        NotifyOfPropertyChange(nameof(HasAkribisRPos));
        return Task.CompletedTask;
    }

    // ========== 耦合旋转轴 D-Pad（总线） ==========

    public Task JogLeftRot(string axisId, int direction)
    {
        // 左耦合 Z 轴反向运行
        if (axisId == "Z")
            direction = -direction;
        return JogBus(axisId switch
        {
            "X" => EAxis.CouplingLThetaX,
            "Y" => EAxis.CouplingLThetaY,
            _ => EAxis.CouplingLThetaZ,
        }, direction);
    }

    public Task JogRightRot(string axisId, int direction)
    {
        // 右耦合 X/Y 与左耦合相反，Z 轴反向运行
        direction = -direction;
        return JogBus(axisId switch
        {
            "X" => EAxis.CouplingRThetaX,
            "Y" => EAxis.CouplingRThetaY,
            _ => EAxis.CouplingRThetaZ,
        }, direction);
    }

    private async Task JogBus(EAxis axis, int direction)
    {
        var distance = RotationJogStep * direction;
        var busId = axis.ToBusAxisId(Station);

        IsBusy = true;
        StatusText = $"{axis.GetDescription()} {(direction > 0 ? "+" : "-")}...";
        NotifyOfPropertyChange(nameof(StatusText));

        var result = await _busAxisDevice.MovePmoveAsync(busId, distance, posiMode: 0);

        IsBusy = false;
        StatusText = result.IsSuccess ? "就绪" : $"运动失败: {result.Message}";
        if (!result.IsSuccess)
            _toastService.ShowWarning($"{axis.GetDescription()} 运动失败:\n{result.Message}");
        NotifyOfPropertyChange(nameof(StatusText));
    }

    // ========== 雅克贝斯耦合直线轴 D-Pad ==========

    private string AkribisLName =>
        Station == WorkPos.Left ? nameof(AkribisLeftCouplingL) : nameof(AkribisRightCouplingL);

    private string AkribisRName =>
        Station == WorkPos.Left ? nameof(AkribisLeftCouplingR) : nameof(AkribisRightCouplingR);

    public Task JogAkribisL(string axisId, int direction) => JogAkribis(AkribisLName, axisId, direction);

    public Task JogAkribisR(string axisId, int direction) => JogAkribis(AkribisRName, axisId, direction);

    private async Task JogAkribis(string instanceName, string axisId, int direction)
    {
        if (!Enum.TryParse<AkribisAxisId>(axisId, out var akAxis))
            return;

        if (!_akribisInstances.TryGetValue(instanceName, out var motion))
        {
            _toastService.ShowWarning($"未找到控制器: {instanceName}");
            return;
        }

        var distance = AkribisJogStep * direction;

        IsBusy = true;
        StatusText = $"{instanceName}.{akAxis} {(direction > 0 ? "+" : "-")}...";
        NotifyOfPropertyChange(nameof(StatusText));

        var result = await motion.MoveRelativeAsync(akAxis, distance);

        IsBusy = false;
        StatusText = result.IsSuccess ? "就绪" : $"运动失败: {result.Message}";
        if (!result.IsSuccess)
            _toastService.ShowWarning($"{instanceName}.{akAxis} 运动失败:\n{result.Message}");
        NotifyOfPropertyChange(nameof(StatusText));
    }

    // ========== 单轴耦合（与单轴耦合节点相同的扫描逻辑） ==========

    /// <summary>点击「单轴耦合」按钮：按配置的模式执行 RX/TX 单轴耦合扫描，完成后显示角度</summary>
    public async Task SingleAxisCoupling()
    {
        if (IsBusy || !HasSingleAxisCoupling)
            return;

        try
        {
            IsBusy = true;
            StatusText = SingleAxisCouplingSource switch
            {
                SingleAxisCouplingMode.Rx => "RX单轴耦合扫描中...",
                SingleAxisCouplingMode.Tx => "TX单轴耦合扫描中...",
                SingleAxisCouplingMode.TxPower => "TX功率耦合扫描中...",
                _ => "单轴耦合扫描中...",
            };
            NotifyOfPropertyChange(nameof(StatusText));

            if (SingleAxisCouplingSource == SingleAxisCouplingMode.Rx)
                await RunRxSingleAxisCoupling();
            else if (SingleAxisCouplingSource == SingleAxisCouplingMode.Tx)
                await RunTxSingleAxisCoupling();
            else if (SingleAxisCouplingSource == SingleAxisCouplingMode.TxPower)
                await RunTxPowerSingleAxisCoupling();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RunRxSingleAxisCoupling()
    {
        if (!CouplingAxis.IsAkribisAxis())
        {
            StatusText = "RX单轴耦合仅支持雅克贝斯耦合直线轴";
            return;
        }

        var (instanceName, akAxis) = CouplingAxis.ToAkribis(Station);
        if (!_akribisInstances.TryGetValue(instanceName, out var motion))
        {
            StatusText = $"未找到控制器: {instanceName}";
            _toastService.ShowWarning($"未找到控制器: {instanceName}");
            return;
        }

        if (NegativeLengthPulse < 0 || PositiveLengthPulse < 0 || StepPulse <= 0 || Channel1 == Channel2 || GapUm <= 0)
        {
            StatusText = "扫描参数无效（长度/步长/通道/间隙）";
            return;
        }

        int startPos = GetAkribisPosition(motion, akAxis);
        var samples = new List<(int Position, double Rsp1, double Rsp2)>();
        var sendChannels = ParseSendChannels();

        _ = _eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
        {
            WorkPos = Station,
            Source = CouplingSource.Rx,
            Type = CouplingSampleType.Start,
            ValueLabel = "RSP",
        });

        // 扫描读取 RSP 期间，停掉后台轮询（MPD/RSP/IPSN 的所有读取）
        bool wasMonitoring = _ispBoard.IsMonitoring(Station);
        if (wasMonitoring)
            _ispBoard.StopMonitoring(Station);

        try
        {
            for (int pos = startPos - NegativeLengthPulse; pos <= startPos + PositiveLengthPulse; pos += StepPulse)
            {
                var moveResult = await motion.MoveAbsAsync(akAxis, pos, Speed > 0 ? Speed : null);
                if (!moveResult.IsSuccess)
                {
                    StatusText = $"移动到 {pos} 失败: {moveResult.Message}";
                    return;
                }

                if (DelayMs > 0)
                    await Task.Delay(DelayMs);

                double rsp1 = 0, rsp2 = 0;
                var readResult = await _ispBoard.ReadRspAsync(Station);
                if (readResult.IsSuccess && readResult.Data is { } data)
                {
                    foreach (var ch in data)
                    {
                        if (ch.Channel == Channel1) rsp1 = ch.RspValue;
                        else if (ch.Channel == Channel2) rsp2 = ch.RspValue;
                    }

                    if (data.All(e => e.RspValue != 0))
                    {
                        var channelValues = sendChannels.Length == 0
                            ? data.OrderBy(d => d.Channel).ToDictionary(d => d.Channel, d => d.RspValue)
                            : data.Where(d => sendChannels.Contains(d.Channel))
                                  .OrderBy(d => d.Channel)
                                  .ToDictionary(d => d.Channel, d => d.RspValue);

                        if (channelValues.Count > 0)
                        {
                            _ = _eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
                            {
                                WorkPos = Station,
                                Source = CouplingSource.Rx,
                                Type = CouplingSampleType.Sample,
                                Position = pos,
                                ChannelValues = channelValues,
                            });
                        }
                    }

                    samples.Add((pos, rsp1, rsp2));
                }
            }
        }
        finally
        {
            // 恢复后台轮询
            if (wasMonitoring)
                await _ispBoard.StartMonitoring(Station);

            // 扫描结束（含异常）移回原位
            await motion.MoveAbsAsync(akAxis, startPos);

            _ = _eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
            {
                WorkPos = Station,
                Source = CouplingSource.Rx,
                Type = CouplingSampleType.End,
            });
        }

        if (samples.Count == 0)
        {
            StatusText = "未采集到 RSP 数据";
            return;
        }

        var peak1 = samples.OrderByDescending(s => s.Rsp1).First();
        var peak2 = samples.OrderByDescending(s => s.Rsp2).First();
        await ShowCouplingResult("RX", motion, akAxis, peak1.Position, peak2.Position);
    }

    private async Task RunTxSingleAxisCoupling()
    {
        if (!CouplingAxis.IsAkribisAxis())
        {
            StatusText = "TX单轴耦合仅支持雅克贝斯耦合直线轴";
            return;
        }

        var (instanceName, akAxis) = CouplingAxis.ToAkribis(Station);
        if (!_akribisInstances.TryGetValue(instanceName, out var motion))
        {
            StatusText = $"未找到控制器: {instanceName}";
            _toastService.ShowWarning($"未找到控制器: {instanceName}");
            return;
        }

        if (NegativeLengthPulse < 0 || PositiveLengthPulse < 0 || StepPulse <= 0 || Speed <= 0
            || Channel1 < 0 || Channel1 > 3 || Channel2 < 0 || Channel2 > 3 || Channel1 == Channel2 || GapUm <= 0)
        {
            StatusText = "扫描参数无效（长度/步长/速度/通道/间隙）";
            return;
        }

        var args = new SingleAxisCouplingArgs
        {
            Axis = (int)akAxis,
            SamplingInterval = StepPulse,
            StartDistance = -NegativeLengthPulse,
            StopDistance = PositiveLengthPulse,
            MaxScanSpeed = Speed,
            MaxReturnSpeed = Speed,
            SpacingWidthUm = GapUm,
            AcquireChannel = 0b1111,
        };

        var result = await motion.SingleAxisCouplingAsync(args);
        if (!result.IsSuccess || result.Data == null)
        {
            StatusText = $"TX单轴耦合失败: {result.Message}";
            _toastService.ShowWarning($"TX单轴耦合失败:\n{result.Message}");
            return;
        }

        var peaks = result.Data.PeakPositions;
        if (!peaks.TryGetValue(Channel1, out var peak1) || !peaks.TryGetValue(Channel2, out var peak2))
        {
            StatusText = $"未获取到通道{Channel1}/{Channel2}的峰值位置";
            return;
        }

        PublishTxCurve(result.Data);

        await ShowCouplingResult("TX", motion, akAxis, peak1, peak2);
    }

    /// <summary>TX功率耦合：逐点移动轴并实时读取功率计槽位功率（dBm），计算峰值与倾斜角度（与「TX功率单轴耦合」节点一致）</summary>
    private async Task RunTxPowerSingleAxisCoupling()
    {
        if (!CouplingAxis.IsAkribisAxis())
        {
            StatusText = "TX功率耦合仅支持雅克贝斯耦合直线轴";
            return;
        }

        var (instanceName, akAxis) = CouplingAxis.ToAkribis(Station);
        if (!_akribisInstances.TryGetValue(instanceName, out var motion))
        {
            StatusText = $"未找到控制器: {instanceName}";
            _toastService.ShowWarning($"未找到控制器: {instanceName}");
            return;
        }

        var meter = _meters.FirstOrDefault(m => m.WorkPos == Station);
        if (meter == null)
        {
            StatusText = $"未找到工位 {Station} 的功率计实例";
            return;
        }

        var slots = ParseSlotList(Slots);
        if (slots.Length == 0)
        {
            StatusText = "必须指定至少一个读取槽";
            return;
        }

        if (NegativeLengthPulse < 0 || PositiveLengthPulse < 0 || StepPulse <= 0
            || Channel1 < 0 || Channel2 < 0 || Channel1 == Channel2 || GapUm <= 0)
        {
            StatusText = "扫描参数无效（长度/步长/通道/间隙）";
            return;
        }

        int startPos = GetAkribisPosition(motion, akAxis);

        // 扫描期间停掉后台轮询，避免并发读写同一连接导致偶发卡住；扫完再恢复
        bool wasMonitoring = meter.IsMonitoring;
        if (wasMonitoring)
            meter.StopMonitoring();

        _ = _eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
        {
            WorkPos = Station,
            Source = CouplingSource.Tx,
            Type = CouplingSampleType.Start,
            ValueLabel = "功率(dBm)",
        });

        var samples = new List<(int Position, double V1, double V2)>();

        try
        {
            for (int pos = startPos - NegativeLengthPulse; pos <= startPos + PositiveLengthPulse; pos += StepPulse)
            {
                var moveResult = await motion.MoveAbsAsync(akAxis, pos, Speed > 0 ? Speed : null);
                if (!moveResult.IsSuccess)
                {
                    StatusText = $"移动到 {pos} 失败: {moveResult.Message}";
                    return;
                }

                if (DelayMs > 0)
                    await Task.Delay(DelayMs);

                var merged = new List<double>();
                foreach (var slot in slots)
                {
                    var readResult = await meter.GetOpmPowerAsync(slot);
                    if (!readResult.IsSuccess || readResult.Data is not { } values)
                    {
                        StatusText = $"读取功率计失败(槽位{slot}): {readResult.Message}";
                        return;
                    }
                    merged.AddRange(values);
                }

                var mergedArr = merged.ToArray();
                if (Channel1 >= mergedArr.Length || Channel2 >= mergedArr.Length)
                {
                    StatusText = $"通道索引 {Channel1}/{Channel2} 越界（合并数组长度 {mergedArr.Length}）";
                    return;
                }

                samples.Add((pos, mergedArr[Channel1], mergedArr[Channel2]));

                // 实时发送到曲线图（key 为合并数组索引）
                var channelValues = new Dictionary<int, double>();
                for (int i = 0; i < mergedArr.Length; i++)
                    channelValues[i] = mergedArr[i];

                _ = _eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
                {
                    WorkPos = Station,
                    Source = CouplingSource.Tx,
                    Type = CouplingSampleType.Sample,
                    Position = pos,
                    ChannelValues = channelValues,
                });
            }
        }
        finally
        {
            await motion.MoveAbsAsync(akAxis, startPos);

            if (wasMonitoring)
                await meter.StartMonitoring();

            _ = _eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
            {
                WorkPos = Station,
                Source = CouplingSource.Tx,
                Type = CouplingSampleType.End,
            });
        }

        if (samples.Count == 0)
        {
            StatusText = "未采集到功率数据";
            return;
        }

        var peak1 = samples.OrderByDescending(s => s.V1).First();
        var peak2 = samples.OrderByDescending(s => s.V2).First();
        await ShowCouplingResult("TX功率", motion, akAxis, peak1.Position, peak2.Position);
    }

    /// <summary>计算倾斜角度与两通道峰值中心，并自动把轴移动到该中心位置（TX/RX 共用）</summary>
    private async Task ShowCouplingResult(string source, IAkribisMotion motion, AkribisAxisId akAxis, double peak1Pos, double peak2Pos)
    {
        // 峰位差（带方向）：两通道峰值位置之差换算为物理距离(um)
        double deltaUm = (peak1Pos - peak2Pos) / PulsePerUm;

        // 所选两通道的实际物理间距 = 相邻通道间隙 × 通道序号间隔
        double channelGapUm = GapUm * Math.Abs(Channel1 - Channel2);

        // θ = atan2(峰位差, 两通道间距)，带符号反映倾斜方向；共峰时角度为 0
        double angleDeg = Math.Atan2(deltaUm, channelGapUm) * 180.0 / Math.PI;

        // 两通道峰值位置的中心（脉冲）——单轴耦合后自动移动到此位置
        double centerPulse = (peak1Pos + peak2Pos) / 2.0;
        int targetPos = (int)Math.Round(centerPulse);

        var moveResult = await motion.MoveAbsAsync(akAxis, targetPos);

        if (moveResult.IsSuccess)
        {
            StatusText = $"{source}单轴耦合完成: 角度 {angleDeg:F4}°, 已移动到峰值中心 {targetPos}";
            _toastService.ShowInfo($"{source}单轴耦合完成\n角度: {angleDeg:F4}°\n已移动到峰值中心: {targetPos}");
        }
        else
        {
            StatusText = $"{source}单轴耦合完成: 角度 {angleDeg:F4}°, 移动到峰值中心 {targetPos} 失败: {moveResult.Message}";
            _toastService.ShowWarning($"{source}单轴耦合完成\n角度: {angleDeg:F4}°\n移动到峰值中心失败: {moveResult.Message}");
        }
    }

    /// <summary>TX 扫描数据一次性返回，批量发布曲线（与 TX 单轴耦合节点一致）</summary>
    private void PublishTxCurve(AkribisCouplingResult result)
    {
        var sendChannels = ParseSendChannels();
        var channels = result.ChannelPower?
            .Where(kv => sendChannels.Length == 0 || sendChannels.Contains(kv.Key))
            .OrderBy(kv => kv.Key)
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<double>)kv.Value);

        if (channels is { Count: > 0 })
        {
            _ = _eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
            {
                WorkPos = Station,
                Source = CouplingSource.Tx,
                Type = CouplingSampleType.Batch,
                Positions = result.AxisPositions,
                ChannelSeries = channels,
            });
        }
    }

    private static int GetAkribisPosition(IAkribisMotion motion, AkribisAxisId axis) => axis switch
    {
        AkribisAxisId.X => motion.PositionX,
        AkribisAxisId.Y => motion.PositionY,
        AkribisAxisId.Z => motion.PositionZ,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    /// <summary>解析「发送通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示全部发送</summary>
    private int[] ParseSendChannels()
    {
        if (string.IsNullOrWhiteSpace(SendChannels))
            return [];

        return SendChannels
            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 0)
            .Distinct()
            .ToArray();
    }

    /// <summary>解析「读取槽」配置：支持中英文逗号/分号/空格分隔；留空返回空数组</summary>
    private static int[] ParseSlotList(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        return text
            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 1)
            .Distinct()
            .OrderBy(v => v)
            .ToArray();
    }

    // ========== 底部按钮 ==========

    public async Task Continue()
    {
        _decisionMade = true;
        Result = CompositeCouplingDialogResult.Continue;
        await TryCloseAsync();
    }

    public async Task Discard()
    {
        _decisionMade = true;
        Result = CompositeCouplingDialogResult.Discard;
        await TryCloseAsync();
    }
}
