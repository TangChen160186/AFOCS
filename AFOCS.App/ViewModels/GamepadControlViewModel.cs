using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.App.Services;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.Devices.Gripper;
using AFOCS.Devices.HeightGauge;
using AFOCS.Devices.PressureSensor;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Services;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

public interface IGamepadControl : ITool;

[Export]
[Export(typeof(IGamepadControl))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class GamepadControlViewModel(
    IBusAxisDevice busAxisDevice, IToastService toastService,
    [ImportMany] IEnumerable<IAkribisMotion> akribisMotions,
    [ImportMany] IEnumerable<IGripper> grippers,
    [ImportMany] IEnumerable<IPressureSensor> pressureSensors,
    IHeightGauge heightGauge,
    IConfigService configService) : Tool, IGamepadControl
{
    private readonly IBusAxisDevice _busAxisDevice = busAxisDevice;
    private readonly IToastService _toastService = toastService;
    private readonly IHeightGauge _heightGauge = heightGauge;
    private readonly IConfigService _configService = configService;
    private readonly Dictionary<string, IAkribisMotion> _akribisInstances = [];
    private readonly Dictionary<string, IGripper> _grippers = [];
    private readonly Dictionary<(WorkPos, PressureSensorType), IPressureSensor> _pressureSensors = [];

    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 390;
    public override double PreferredHeight => 600;

    public override string DisplayName => "手柄控制";

    // ========== 工位 ==========

    private WorkPos _selectedStation = WorkPos.Left;
    public WorkPos SelectedStation
    {
        get => _selectedStation;
        set
        {
            if (Set(ref _selectedStation, value))
            {
                NotifyOfPropertyChange(nameof(AkribisLName));
                NotifyOfPropertyChange(nameof(AkribisRName));
                NotifyOfPropertyChange(nameof(AkribisLDisplay));
                NotifyOfPropertyChange(nameof(AkribisRDisplay));
                NotifyOfPropertyChange(nameof(GripperLName));
                NotifyOfPropertyChange(nameof(GripperRName));
                ReadAkribisPositions();
                ReadGripperPositions();
                ReadPressureValues();
                RefreshAllDisplay();
            }
        }
    }
    // ========== 步长 ==========

    public int CameraJogStep
    {
        get;
        set => Set(ref field, value);
    } = 1000;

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


    // ========== Akribis 实例信息 ==========

    public string AkribisLName =>
        SelectedStation == WorkPos.Left ? nameof(AkribisLeftCouplingL) : nameof(AkribisRightCouplingL);

    public string AkribisRName =>
        SelectedStation == WorkPos.Left ? nameof(AkribisLeftCouplingR) : nameof(AkribisRightCouplingR);

    public string AkribisLDisplay =>
        SelectedStation == WorkPos.Left ? "左工位 - L耦合" : "右工位 - L耦合";

    public string AkribisRDisplay =>
        SelectedStation == WorkPos.Left ? "左工位 - R耦合" : "右工位 - R耦合";

    // ========== 夹爪信息 ==========

    public int GripperStep
    {
        get;
        set => Set(ref field, value);
    } = 50;

    public string GripperLName =>
        SelectedStation == WorkPos.Left ? nameof(LeftCouplingLGripper) : nameof(RightCouplingLGripper);

    public string GripperRName =>
        SelectedStation == WorkPos.Left ? nameof(LeftCouplingRGripper) : nameof(RightCouplingRGripper);

    // ========== 位置显示字段 ==========

    private double _camX, _camY, _camZ, _camSide;
    public string CameraPosXText => $"X:{_camX:F1}";
    public string CameraPosYText => $"Y:{_camY:F1}";
    public string CameraPosZText => $"Z:{_camZ:F1}";
    public string CameraSidePosText => $"侧Y: {_camSide:F1}";
    public bool HasCameraPos => !double.IsNaN(_camX);

    private double _lrx, _lry, _lrz;
    public string LeftRotPosXText => $"θX:{_lrx:F1}";
    public string LeftRotPosYText => $"θY:{_lry:F1}";
    public string LeftRotPosZText => $"θZ:{_lrz:F1}";
    public bool HasLeftRotPos => !double.IsNaN(_lrx);

    private double _rrx, _rry, _rrz;
    public string RightRotPosXText => $"θX:{_rrx:F1}";
    public string RightRotPosYText => $"θY:{_rry:F1}";
    public string RightRotPosZText => $"θZ:{_rrz:F1}";
    public bool HasRightRotPos => !double.IsNaN(_rrx);

    private int _alx, _aly, _alz;
    public string AkribisLPosXText => $"X:{_alx}";
    public string AkribisLPosYText => $"Y:{_aly}";
    public string AkribisLPosZText => $"Z:{_alz}";
    public bool HasAkribisLPos => _akribisInstances.ContainsKey(AkribisLName);

    private int _arx, _ary, _arz;
    public string AkribisRPosXText => $"X:{_arx}";
    public string AkribisRPosYText => $"Y:{_ary}";
    public string AkribisRPosZText => $"Z:{_arz}";
    public bool HasAkribisRPos => _akribisInstances.ContainsKey(AkribisRName);

    private int _glpos, _grpos;
    public string GripperLPosText => $"{_glpos} / 400";
    public string GripperRPosText => $"{_grpos} / 400";

    // ========== 压力值显示字段 ==========

    private int _plx, _ply, _plz;          // 左耦合
    private int _prx, _pry, _prz;          // 右耦合
    private int _pdx, _pdy, _pdz;          // 点胶
    public string PressureLText => $"X:{_plx,5}  Y:{_ply,5}  Z:{_plz,5}";
    public string PressureRText => $"X:{_prx,5}  Y:{_pry,5}  Z:{_prz,5}";
    public string PressureDispenseText => $"X:{_pdx,5}  Y:{_pdy,5}  Z:{_pdz,5}";
    public bool HasPressureL => _pressureSensors.ContainsKey((SelectedStation, PressureSensorType.LeftCoupling));
    public bool HasPressureR => _pressureSensors.ContainsKey((SelectedStation, PressureSensorType.RightCoupling));
    public bool HasPressureDispense => _pressureSensors.ContainsKey((SelectedStation, PressureSensorType.Dispense));

    // ========== 测高仪显示字段 ==========

    private string _hg1 = "", _hg2 = "", _hg3 = "", _hg4 = "";   // 通道 1~4
    public string HeightCh1Text => _hg1;
    public string HeightCh2Text => _hg2;
    public string HeightCh3Text => _hg3;
    public string HeightCh4Text => _hg4;
    public bool HasHeightGauge => _heightGauge.IsConnected;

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

    protected override Task OnInitializedAsync(CancellationToken cancellationToken)
    {
        foreach (var motion in akribisMotions)
        {
            var name = motion.GetType().Name;
            _akribisInstances[name] = motion;
            motion.PositionChanged += OnAkribisPositionChanged;
        }

        foreach (var gripper in grippers)
        {
            var name = gripper.GetType().Name;
            _grippers[name] = gripper;
            gripper.DataChanged += OnGripperDataChanged;
        }

        foreach (var sensor in pressureSensors)
        {
            _pressureSensors[(sensor.WorkPos, sensor.SensorType)] = sensor;
            sensor.DataChanged += OnPressureDataChanged;
        }

        _heightGauge.DataChanged += OnHeightDataChanged;

        _busAxisDevice.AxisStateChanged += OnBusAxisStateChanged;
        return base.OnInitializedAsync(cancellationToken);
    }


    // ========== 总线轴位置事件 ==========

    private void OnBusAxisStateChanged(object? sender, BusAxisStateChangedEventArgs e)
    {
        var (axis, station) = FromBusAxisId(e.BusAxisId);

        // 只处理匹配当前工位的事件
        if (station != SelectedStation) return;

        switch (axis)
        {
            case EAxis.CamUpX: _camX = e.Position; break;
            case EAxis.CamUpY: _camY = e.Position; break;
            case EAxis.CamUpZ: _camZ = e.Position; break;
            case EAxis.CamSideY: _camSide = e.Position; break;
            case EAxis.CouplingLThetaX: _lrx = e.Position; break;
            case EAxis.CouplingLThetaY: _lry = e.Position; break;
            case EAxis.CouplingLThetaZ: _lrz = e.Position; break;
            case EAxis.CouplingRThetaX: _rrx = e.Position; break;
            case EAxis.CouplingRThetaY: _rry = e.Position; break;
            case EAxis.CouplingRThetaZ: _rrz = e.Position; break;
            default: return;
        }

        Execute.OnUIThreadAsync(() => RefreshAllDisplay());
    }

    /// <summary>从 BusAxisId 反向解析为 (EAxis, 工位)</summary>
    private static (EAxis Axis, WorkPos Station) FromBusAxisId(BusAxisId busAxisId)
    {
        int val = (int)busAxisId;
        var station = val >= 10 ? WorkPos.Right : WorkPos.Left;
        int axisVal = val >= 10 ? val - 10 : val;
        return ((EAxis)axisVal, station);
    }

    // ========== 雅克贝斯位置事件 ==========

    private void OnAkribisPositionChanged(object? sender, AkribisPositionChangedEventArgs e)
    {
        if (sender is not IAkribisMotion motion) return;
        var name = motion.GetType().Name;

        if (name == AkribisLName)
        {
            _alx = e.X;
            _aly = e.Y;
            _alz = e.Z;
        }
        else if (name == AkribisRName)
        {
            _arx = e.X;
            _ary = e.Y;
            _arz = e.Z;
        }
        else return;

        Execute.OnUIThreadAsync(() => RefreshAllDisplay());
    }

    private void ReadAkribisPositions()
    {
        if (_akribisInstances.TryGetValue(AkribisLName, out var mL))
        {
            _alx = mL.PositionX;
            _aly = mL.PositionY;
            _alz = mL.PositionZ;
        }
        if (_akribisInstances.TryGetValue(AkribisRName, out var mR))
        {
            _arx = mR.PositionX;
            _ary = mR.PositionY;
            _arz = mR.PositionZ;
        }
    }

    // ========== 夹爪位置事件 ==========

    private void OnGripperDataChanged(object? sender, GripperDataChangedEventArgs e)
    {
        if (sender is not IGripper gripper) return;
        var name = gripper.GetType().Name;

        if (name == GripperLName)
            _glpos = e.CurrentPosition;
        else if (name == GripperRName)
            _grpos = e.CurrentPosition;
        else return;

        Execute.OnUIThreadAsync(() => RefreshAllDisplay());
    }

    private void ReadGripperPositions()
    {
        if (_grippers.TryGetValue(GripperLName, out var gL))
            _glpos = gL.CurrentPosition;
        if (_grippers.TryGetValue(GripperRName, out var gR))
            _grpos = gR.CurrentPosition;
    }

    // ========== 压力事件 ==========

    private void OnPressureDataChanged(object? sender, PressureDataChangedEventArgs e)
    {
        if (sender is not IPressureSensor sensor) return;

        // 只处理匹配当前工位的事件
        if (sensor.WorkPos != SelectedStation) return;

        switch (sensor.SensorType)
        {
            case PressureSensorType.LeftCoupling: (_plx, _ply, _plz) = (e.X, e.Y, e.Z); break;
            case PressureSensorType.RightCoupling: (_prx, _pry, _prz) = (e.X, e.Y, e.Z); break;
            case PressureSensorType.Dispense: (_pdx, _pdy, _pdz) = (e.X, e.Y, e.Z); break;
            default: return;
        }

        Execute.OnUIThreadAsync(() => RefreshAllDisplay());
    }

    private void ReadPressureValues()
    {
        if (_pressureSensors.TryGetValue((SelectedStation, PressureSensorType.LeftCoupling), out var sL))
            (_plx, _ply, _plz) = (sL.GetX(), sL.GetY(), sL.GetZ());
        if (_pressureSensors.TryGetValue((SelectedStation, PressureSensorType.RightCoupling), out var sR))
            (_prx, _pry, _prz) = (sR.GetX(), sR.GetY(), sR.GetZ());
        if (_pressureSensors.TryGetValue((SelectedStation, PressureSensorType.Dispense), out var sD))
            (_pdx, _pdy, _pdz) = (sD.GetX(), sD.GetY(), sD.GetZ());
    }

    // ========== 测高仪事件 ==========

    private void OnHeightDataChanged(object? sender, HeightDataChangedEventArgs e)
    {
        _hg1 = e.Heights[0];
        _hg2 = e.Heights[1];
        _hg3 = e.Heights[2];
        _hg4 = e.Heights[3];

        Execute.OnUIThreadAsync(() => RefreshAllDisplay());
    }

    private Task RefreshAllDisplay()
    {
        NotifyOfPropertyChange(nameof(CameraPosXText));
        NotifyOfPropertyChange(nameof(CameraPosYText));
        NotifyOfPropertyChange(nameof(CameraPosZText));
        NotifyOfPropertyChange(nameof(CameraSidePosText));
        NotifyOfPropertyChange(nameof(HasCameraPos));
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
        NotifyOfPropertyChange(nameof(GripperLPosText));
        NotifyOfPropertyChange(nameof(GripperRPosText));
        NotifyOfPropertyChange(nameof(PressureLText));
        NotifyOfPropertyChange(nameof(PressureRText));
        NotifyOfPropertyChange(nameof(PressureDispenseText));
        NotifyOfPropertyChange(nameof(HeightCh1Text));
        NotifyOfPropertyChange(nameof(HeightCh2Text));
        NotifyOfPropertyChange(nameof(HeightCh3Text));
        NotifyOfPropertyChange(nameof(HeightCh4Text));
        NotifyOfPropertyChange(nameof(HasHeightGauge));

        return Task.CompletedTask;
    }

    // ========== 总线轴 D-Pad ==========

    public async Task JogBusCamera(string axisId, int direction)
    {
        var config = await LoadDirectionAsync();
        if (config.Camera.IsInverted(axisId)) direction = -direction;
        await JogBus(axisId switch
        {
            "X" => "CamUpX", "Y" => "CamUpY", "Z" => "CamUpZ", _ => axisId,
        }, direction);
    }

    public async Task JogBusCameraSide(int direction)
    {
        var config = await LoadDirectionAsync();
        if (config.Camera.Side) direction = -direction;
        await JogBus("CamSideY", direction);
    }

    public async Task JogBusLeftRot(string axisId, int direction)
    {
        var config = await LoadDirectionAsync();
        if (config.LeftRot.IsInverted(axisId)) direction = -direction;
        await JogBus(axisId switch
        {
            "X" => "CouplingLThetaX", "Y" => "CouplingLThetaY", "Z" => "CouplingLThetaZ", _ => axisId,
        }, direction);
    }

    public async Task JogBusRightRot(string axisId, int direction)
    {
        var config = await LoadDirectionAsync();
        if (config.RightRot.IsInverted(axisId)) direction = -direction;
        await JogBus(axisId switch
        {
            "X" => "CouplingRThetaX", "Y" => "CouplingRThetaY", "Z" => "CouplingRThetaZ", _ => axisId,
        }, direction);
    }

    private async Task JogBus(string axisName, int direction)
    {
        if (!Enum.TryParse<EAxis>(axisName, out var axis)) return;

        // 根据轴类型选择步长：相机轴用 CameraJogStep，角度轴用 RotationJogStep
        var step = axis.IsCameraAxis() ? CameraJogStep : RotationJogStep;
        var distance = step * direction;
        var busId = axis.ToBusAxisId(SelectedStation);

        IsBusy = true;
        StatusText = $"{axisName} {(direction > 0 ? "+" : "-")}...";
        NotifyOfPropertyChange(nameof(StatusText));
        NotifyOfPropertyChange(nameof(IsBusy));

        var result = await _busAxisDevice.MovePmoveAsync(busId, distance, posiMode: 0);

        IsBusy = false;
        if (result.IsSuccess)
            StatusText = "就绪";
        else
            _toastService.ShowWarning($"{axisName} 运动失败:\n{result.Message}");
        NotifyOfPropertyChange(nameof(StatusText));
        NotifyOfPropertyChange(nameof(IsBusy));
    }

    // ========== 雅克贝斯 D-Pad ==========

    public async Task JogAkribisL(string axisId, int direction)
    {
        var config = await LoadDirectionAsync();
        if (config.AkribisL.IsInverted(axisId)) direction = -direction;
        await JogAkribis(AkribisLName, axisId, direction);
    }

    public async Task JogAkribisR(string axisId, int direction)
    {
        var config = await LoadDirectionAsync();
        if (config.AkribisR.IsInverted(axisId)) direction = -direction;
        await JogAkribis(AkribisRName, axisId, direction);
    }

    private async Task JogAkribis(string instanceName, string axisId, int direction)
    {
        if (!Enum.TryParse<AkribisAxisId>(axisId, out var akAxis)) return;

        if (!_akribisInstances.TryGetValue(instanceName, out var motion))
        {
            _toastService.ShowWarning($"未找到控制器: {instanceName}");
            return;
        }

        var distance = AkribisJogStep * direction;

        IsBusy = true;
        StatusText = $"{instanceName}.{akAxis} {(direction > 0 ? "+" : "-")}...";
        NotifyOfPropertyChange(nameof(StatusText));
        NotifyOfPropertyChange(nameof(IsBusy));

        var result = await motion.MoveRelativeAsync(akAxis, distance);

        IsBusy = false;
        if (result.IsSuccess)
            StatusText = "就绪";
        else
            _toastService.ShowWarning($"{instanceName}.{akAxis} 运动失败:\n{result.Message}");
        NotifyOfPropertyChange(nameof(StatusText));
        NotifyOfPropertyChange(nameof(IsBusy));
    }

    // ========== 夹爪控制 ==========

    public Task JogGripperL(int direction) => JogGripper(GripperLName, direction);
    public Task JogGripperR(int direction) => JogGripper(GripperRName, direction);

    private async Task JogGripper(string gripperName, int direction)
    {
        if (!_grippers.TryGetValue(gripperName, out var gripper))
        {
            _toastService.ShowWarning($"未找到夹爪: {gripperName}");
            return;
        }

        var target = gripper.CurrentPosition + GripperStep * direction;
        target = Math.Clamp(target, 0, 400);

        IsBusy = true;
        StatusText = $"{gripper.GripperType} {(direction > 0 ? "打开" : "关闭")} → {target}";
        NotifyOfPropertyChange(nameof(StatusText));
        NotifyOfPropertyChange(nameof(IsBusy));

        var result = await gripper.MoveAsync(speed: 100, position: (ushort)target);

        IsBusy = false;
        if (result.IsSuccess)
            StatusText = "就绪";
        else
            _toastService.ShowWarning($"{gripper.GripperType} 运动失败:\n{result.Message}");
        NotifyOfPropertyChange(nameof(StatusText));
        NotifyOfPropertyChange(nameof(IsBusy));
    }

    // ========== 方向配置 ==========

    /// <summary>读取当前工位的手柄方向配置；未配置时使用默认值（与历史硬编码行为一致）。</summary>
    private async Task<StationGamepadDirection> LoadDirectionAsync()
    {
        var config = await _configService.LoadAsync<GamepadDirectionConfig>();
        if (config == null)
            return new StationGamepadDirection();
        return SelectedStation == WorkPos.Left ? config.Left : config.Right;
    }
}
