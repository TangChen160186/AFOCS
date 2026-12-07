using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using AFOCS.App.Commands;
using AFOCS.App.Models;
using AFOCS.App.Services;
using AFOCS.Devices.IspBoard;
using AFOCS.Devices.OpticalSwitch;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Framework.Framework;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

/// <summary>
/// 工位总览生产信息面板基类：统计良品 / 不良个数（订阅流程执行完成消息）、
/// 显示 IPSN（订阅 ISP Board 事件）与胶水 SN（读取生产信息配置）。
/// </summary>
public abstract class StationOverviewViewModelBase : WindowBase, IHandle<FlowExecutionCompletedMessage>
{
    private readonly WorkPos _workPos;
    private readonly IIspBoardDevice _ispBoard;
    private readonly IConfigService _configService;
    private readonly IFlowExecutionService _flowExecutionService;
    private readonly IAxisStopService _axisStopService;
    private readonly IOpticalSwitch _opticalSwitch;
    private readonly IWindowManager _windowManager;
    private readonly IToastService _toastService;

    private int _goodCount;
    public int GoodCount
    {
        get => _goodCount;
        private set => Set(ref _goodCount, value);
    }

    private int _badCount;
    public int BadCount
    {
        get => _badCount;
        private set => Set(ref _badCount, value);
    }

    private string _ipsn = string.Empty;
    public string Ipsn
    {
        get => _ipsn;
        private set => Set(ref _ipsn, value);
    }

    public string GlueSn { get; private set; } = string.Empty;

    /// <summary>16 组光开关当前状态指示（圆圈）</summary>
    public ObservableCollection<OpticalSwitchIndicator> OpticalSwitches { get; }

    /// <summary>流程是否正在执行（执行期间仅允许急停 / 取消）</summary>
    private bool _isFlowRunning;
    public bool IsFlowRunning
    {
        get => _isFlowRunning;
        private set
        {
            if (Set(ref _isFlowRunning, value))
            {
                NotifyOfPropertyChange(nameof(CanStart));
                NotifyOfPropertyChange(nameof(CanHome));
                NotifyOfPropertyChange(nameof(CanSafePosition));
                NotifyOfPropertyChange(nameof(CanGlueDispenseTest));
                NotifyOfPropertyChange(nameof(CanRetest));
                NotifyOfPropertyChange(nameof(CanShearForceTest));
            }
        }
    }

    public bool CanStart => !IsFlowRunning;
    public bool CanHome => !IsFlowRunning;
    public bool CanSafePosition => !IsFlowRunning;
    public bool CanGlueDispenseTest => !IsFlowRunning;
    public bool CanRetest => !IsFlowRunning;
    public bool CanShearForceTest => !IsFlowRunning;

    protected StationOverviewViewModelBase(
        WorkPos workPos,
        IIspBoardDevice ispBoard,
        IConfigService configService,
        IFlowExecutionService flowExecutionService,
        IAxisStopService axisStopService,
        IOpticalSwitch opticalSwitch,
        IEventAggregator events,
        IWindowManager windowManager,
        IToastService toastService)
    {
        _workPos = workPos;
        _ispBoard = ispBoard;
        _configService = configService;
        _flowExecutionService = flowExecutionService;
        _axisStopService = axisStopService;
        _opticalSwitch = opticalSwitch;
        _windowManager = windowManager;
        _toastService = toastService;

        OpticalSwitches = new ObservableCollection<OpticalSwitchIndicator>();
        for (int i = 1; i <= 16; i++)
            OpticalSwitches.Add(new OpticalSwitchIndicator(i));

        // 用当前缓存快照初始化（不访问硬件），后续由轮询事件更新
        foreach (var kv in _opticalSwitch.GetChannelStatus())
            OpticalSwitches.FirstOrDefault(o => o.Number == kv.Key)?.Update(kv.Value);

        var config = Task.Run(() => configService.LoadAsync<ProductionInfoConfig>()).GetAwaiter().GetResult();
        GlueSn = workPos == WorkPos.Left
            ? config?.Left.GlueSn ?? string.Empty
            : config?.Right.GlueSn ?? string.Empty;

        _ispBoard.IpsnDataUpdated += OnIpsnDataUpdated;
        _opticalSwitch.StatusChanged += OnOpticalSwitchStatusChanged;
        events.SubscribeOnUIThread(this);
    }

    private void OnIpsnDataUpdated(object? sender, IpsnData data)
    {
        if (data.WorkPos != _workPos)
            return;

        Execute.OnUIThread(() => Ipsn = data.Text);
    }

    private void OnOpticalSwitchStatusChanged(object? sender, OpticalSwitchStatusChangedEventArgs e)
    {
        Execute.OnUIThread(() =>
        {
            foreach (var kv in e.ChannelStatus)
                OpticalSwitches.FirstOrDefault(o => o.Number == kv.Key)?.Update(kv.Value);
        });
    }

    public Task HandleAsync(FlowExecutionCompletedMessage message, CancellationToken cancellationToken)
    {
        if (message.WorkPos != _workPos)
            return Task.CompletedTask;

        if (message.Success)
            GoodCount++;
        else
            BadCount++;

        return Task.CompletedTask;
    }

    /// <summary>启动：校验开班校准有效期 + 耗材后，执行配置的逻辑流程（计入良品 / 不良）</summary>
    public async Task Start()
    {
        if (!await ValidateShiftCalibrationAsync())
            return;
        if (!await ValidateConsumablesAsync())
            return;

        await ExecuteConfiguredFlowAsync(i => i.LogicFlowPath, reportResult: true);
    }

    /// <summary>校验开班校准是否过期：无成功校验记录或超过有效期均阻止启动。</summary>
    private async Task<bool> ValidateShiftCalibrationAsync()
    {
        var config = await _configService.LoadAsync<ShiftCalibrationConfig>();
        var station = config?.GetStation(_workPos);
        var last = station?.GetLastSuccessTime();

        if (last == null)
        {
            _toastService.ShowWarning("尚未进行开班校准，请先完成开班校准");
            return false;
        }

        double hours = config?.ValidityHours ?? 8;
        if (hours > 0 && DateTime.Now > last.Value.AddHours(hours))
        {
            _toastService.ShowWarning("开班校准已过期，请重新进行开班校准");
            return false;
        }

        return true;
    }

    /// <summary>回零：执行配置的回零流程（不计入良品 / 不良）</summary>
    public Task Home() => ExecuteConfiguredFlowAsync(i => i.HomeFlowPath, reportResult: false);

    /// <summary>安全位：执行配置的安全位置流程（不计入良品 / 不良）</summary>
    public Task SafePosition() => ExecuteConfiguredFlowAsync(i => i.SafePositionFlowPath, reportResult: false);

    /// <summary>点胶测试：执行配置的胶水点胶量测试流程（不计入良品 / 不良）</summary>
    public Task GlueDispenseTest() => ExecuteConfiguredFlowAsync(i => i.GlueDispenseTestFlowPath, reportResult: false);

    /// <summary>复测：执行配置的复测流程（计入良品 / 不良）</summary>
    public Task Retest() => ExecuteConfiguredFlowAsync(i => i.RetestFlowPath, reportResult: true);

    /// <summary>剪切力测试：执行配置的剪切力测试流程（不计入良品 / 不良）</summary>
    public Task ShearForceTest() => ExecuteConfiguredFlowAsync(i => i.ShearForceTestFlowPath, reportResult: false);

    /// <summary>耗材设置：打开耗材弹窗（最大次数与 SN 格式只读）</summary>
    public async Task ConsumableSettings()
    {
        var dialog = IoC.Get<ConsumableDialogViewModel>();
        await _windowManager.ShowDialogAsync(dialog);
    }

    /// <summary>系统校准：打开插损（跳线偏移）补偿窗口，并定位到当前工位。</summary>
    public Task OpenSystemCalibration()
        => ViewSystemCalibrationCommandHandler.EnsureWindowAsync(_workPos);

    /// <summary>开班校准：打开开班校准窗口，并定位到当前工位。</summary>
    public Task OpenShiftCalibration()
        => ViewShiftCalibrationCommandHandler.EnsureWindowAsync(_workPos);

    /// <summary>取消：取消正在运行的流程，并停止当前工位所有轴（与流程编辑器的取消按钮效果一致）</summary>
    public async Task Cancel()
    {
        // 先取消流程（立即取消令牌，让正在等待的节点尽快退出），再停止所有轴
        _flowExecutionService.CancelExecution(_workPos, emergency: false);
        await _axisStopService.StopAllAxesAsync(_workPos, emergency: false);
    }

    /// <summary>序列号是否符合「通用」格式（首字母 + 长度）；空或长度不符均视为无效。</summary>
    private static bool IsSnValid(string sn, string prefix, int length)
        => !string.IsNullOrWhiteSpace(sn)
           && sn.Length == length
           && sn.StartsWith(prefix ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    /// <summary>启动前的耗材校验：序列号格式不正确或已达到最大次数时提示并返回 false。</summary>
    private async Task<bool> ValidateConsumablesAsync()
    {
        var config = await _configService.LoadAsync<ConsumableConfig>();
        if (config == null)
            return true;

        var info = _workPos == WorkPos.Left ? config.Left : config.Right;
        var format = config.Format;
        var issues = new List<string>();

        if (!IsSnValid(info.SocketSerialNumber, format.SocketSnPrefix, format.SocketSnLength))
            issues.Add($"加电座序列号不正确（应为 {format.SocketSnPrefix} 开头共 {format.SocketSnLength} 位）");
        if (!IsSnValid(info.Fiber1SerialNumber, format.FiberSnPrefix, format.FiberSnLength))
            issues.Add($"光纤1序列号不正确（应为 {format.FiberSnPrefix} 开头共 {format.FiberSnLength} 位）");
        if (!IsSnValid(info.Fiber2SerialNumber, format.FiberSnPrefix, format.FiberSnLength))
            issues.Add($"光纤2序列号不正确（应为 {format.FiberSnPrefix} 开头共 {format.FiberSnLength} 位）");

        if (info.SocketPowerOnCount >= info.SocketMaxPowerOnCount)
            issues.Add($"加电次数已达最大值（{info.SocketPowerOnCount}/{info.SocketMaxPowerOnCount}）");
        if (info.Fiber1InsertCount >= info.Fiber1MaxInsertCount)
            issues.Add($"光纤1插拔次数已达最大值（{info.Fiber1InsertCount}/{info.Fiber1MaxInsertCount}）");
        if (info.Fiber2InsertCount >= info.Fiber2MaxInsertCount)
            issues.Add($"光纤2插拔次数已达最大值（{info.Fiber2InsertCount}/{info.Fiber2MaxInsertCount}）");

        if (issues.Count == 0)
            return true;

        _toastService.ShowWarning("无法启动：\n" + string.Join("\n", issues.Select(i => "• " + i)));
        return false;
    }

    private async Task ExecuteConfiguredFlowAsync(Func<StationProductionInfo, string> pathSelector, bool reportResult)
    {
        var config = await _configService.LoadAsync<ProductionInfoConfig>();
        var info = _workPos == WorkPos.Left ? config?.Left : config?.Right;
        if (info == null)
            return;

        var path = pathSelector(info);
        if (string.IsNullOrWhiteSpace(path))
            return;

        IsFlowRunning = true;
        try
        {
            await _flowExecutionService.ExecuteFlowAsync(path, _workPos, reportResult);
        }
        finally
        {
            IsFlowRunning = false;
        }
    }

    protected override Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        _ispBoard.IpsnDataUpdated -= OnIpsnDataUpdated;
        _opticalSwitch.StatusChanged -= OnOpticalSwitchStatusChanged;
        return base.OnDeactivateAsync(close, cancellationToken);
    }
}

/// <summary>
/// 左工位总览窗口：固定 3 行 2 列布局，集成流程节点监视、上下相机实时图像、
/// RSP/MPD 监控以及 RX/TX 耦合曲线，不再需要用户逐个打开各工具面板。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class LeftStationOverviewViewModel : StationOverviewViewModelBase
{
    public LeftFlowMonitorViewModel FlowMonitor { get; }

    public LeftUpCameraViewModel UpCamera { get; }

    public LeftDownCameraViewModel DownCamera { get; }

    public LeftStationMonitorViewModel StationMonitor { get; }

    public RxCouplingCurveLeftViewModel RxCurve { get; }

    public TxCouplingCurveLeftViewModel TxCurve { get; }

    [ImportingConstructor]
    public LeftStationOverviewViewModel(
        LeftFlowMonitorViewModel flowMonitor,
        LeftUpCameraViewModel upCamera,
        LeftDownCameraViewModel downCamera,
        LeftStationMonitorViewModel stationMonitor,
        RxCouplingCurveLeftViewModel rxCurve,
        TxCouplingCurveLeftViewModel txCurve,
        IIspBoardDevice ispBoard,
        IConfigService configService,
        IFlowExecutionService flowExecutionService,
        IAxisStopService axisStopService,
        IOpticalSwitch opticalSwitch,
        IEventAggregator events,
        IWindowManager windowManager,
        IToastService toastService)
        : base(WorkPos.Left, ispBoard, configService, flowExecutionService, axisStopService, opticalSwitch, events, windowManager, toastService)
    {
        FlowMonitor = flowMonitor;
        UpCamera = upCamera;
        DownCamera = downCamera;
        StationMonitor = stationMonitor;
        RxCurve = rxCurve;
        TxCurve = txCurve;
        DisplayName = "左工位总览";
    }
}

/// <summary>
/// 右工位总览窗口：与左工位对称，固定 3 行 2 列布局集成各监控组件。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class RightStationOverviewViewModel : StationOverviewViewModelBase
{
    public RightFlowMonitorViewModel FlowMonitor { get; }

    public RightUpCameraViewModel UpCamera { get; }

    public RightDownCameraViewModel DownCamera { get; }

    public RightStationMonitorViewModel StationMonitor { get; }

    public RxCouplingCurveRightViewModel RxCurve { get; }

    public TxCouplingCurveRightViewModel TxCurve { get; }

    [ImportingConstructor]
    public RightStationOverviewViewModel(
        RightFlowMonitorViewModel flowMonitor,
        RightUpCameraViewModel upCamera,
        RightDownCameraViewModel downCamera,
        RightStationMonitorViewModel stationMonitor,
        RxCouplingCurveRightViewModel rxCurve,
        TxCouplingCurveRightViewModel txCurve,
        IIspBoardDevice ispBoard,
        IConfigService configService,
        IFlowExecutionService flowExecutionService,
        IAxisStopService axisStopService,
        IOpticalSwitch opticalSwitch,
        IEventAggregator events,
        IWindowManager windowManager,
        IToastService toastService)
        : base(WorkPos.Right, ispBoard, configService, flowExecutionService, axisStopService, opticalSwitch, events, windowManager, toastService)
    {
        FlowMonitor = flowMonitor;
        UpCamera = upCamera;
        DownCamera = downCamera;
        StationMonitor = stationMonitor;
        RxCurve = rxCurve;
        TxCurve = txCurve;
        DisplayName = "右工位总览";
    }
}

/// <summary>光开关单组状态指示（16 组圆圈之一）</summary>
public class OpticalSwitchIndicator : PropertyChangedBase
{
    public OpticalSwitchIndicator(int number)
    {
        Number = number;
        Label = $"组{number} 未知";
    }

    public int Number { get; }

    public int Channel { get; private set; } = -1;

    public Brush Brush { get; private set; } = new SolidColorBrush(Colors.Gray);

    public string Label { get; private set; }

    public void Update(int channel)
    {
        Channel = channel;
        Brush = channel switch
        {
            0 => new SolidColorBrush(Color.FromRgb(0x2E, 0x9E, 0x5B)),
            1 => new SolidColorBrush(Color.FromRgb(0xF0, 0xAD, 0x4E)),
            _ => new SolidColorBrush(Colors.Gray),
        };
        Label = channel is 0 or 1 ? $"组{Number} 口子{channel + 1}" : $"组{Number} 未知";
        NotifyOfPropertyChange(nameof(Brush));
        NotifyOfPropertyChange(nameof(Label));
    }
}