using System.ComponentModel.Composition;
using AFOCS.Devices.IO;
using AFOCS.Devices.PressureSensor;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Services;

/// <summary>
/// 压力报警联动服务：订阅所有压力传感器的报警事件。
/// 某工位任一压力通道报警 → 打开红色塔灯 + 停止该工位所有轴；
/// 所有工位的报警都解除后 → 关闭红色塔灯。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class PressureAlarmService
{
    private readonly IIoDevice _ioDevice;
    private readonly IAxisStopService _axisStopService;
    private readonly IFlowExecutionService _flowExecutionService;
    private readonly ILogger _logger;
    private readonly object _gate = new();

    /// <summary>每个工位当前处于报警状态的 (传感器, 通道) 集合</summary>
    private readonly Dictionary<WorkPos, HashSet<AlarmKey>> _alarmsByStation = [];

    [ImportingConstructor]
    public PressureAlarmService(
        IIoDevice ioDevice,
        IAxisStopService axisStopService,
        IFlowExecutionService flowExecutionService,
        [ImportMany] IEnumerable<IPressureSensor> pressureSensors,
        ILogger logger)
    {
        _ioDevice = ioDevice;
        _axisStopService = axisStopService;
        _flowExecutionService = flowExecutionService;
        _logger = logger;

        foreach (var sensor in pressureSensors)
            sensor.AlarmTriggered += OnAlarmTriggered;

        _logger.Information("[压力报警] 联动服务已启动，共订阅 {Count} 个压力传感器", pressureSensors.Count());
    }

    private void OnAlarmTriggered(object? sender, PressureAlarmEventArgs e)
    {
        if (sender is not IPressureSensor sensor)
            return;

        var workPos = sensor.WorkPos;
        var key = new AlarmKey(sensor, e.Channel);

        bool wasAnyAlarm, nowAnyAlarm;
        bool stationWasAlarm, stationNowAlarm;

        lock (_gate)
        {
            wasAnyAlarm = _alarmsByStation.Values.Any(s => s.Count > 0);

            if (!_alarmsByStation.TryGetValue(workPos, out var set))
            {
                set = [];
                _alarmsByStation[workPos] = set;
            }

            stationWasAlarm = set.Count > 0;

            if (e.IsActive)
                set.Add(key);
            else
                set.Remove(key);

            stationNowAlarm = set.Count > 0;
            nowAnyAlarm = _alarmsByStation.Values.Any(s => s.Count > 0);
        }

        // 该工位从无报警 → 有报警：先取消正在运行的流程（立即取消令牌），再停止该工位所有轴（只触发一次，避免反复停轴）
        if (!stationWasAlarm && stationNowAlarm)
        {
            _logger.Warning("[压力报警] {Station} 触发压力报警，取消流程并停止该工位所有轴", workPos);
            _flowExecutionService.CancelExecution(workPos, emergency: false);
            _ = StopStationAsync(workPos);
        }

        // 全局从无报警 → 有报警：打开红灯
        if (!wasAnyAlarm && nowAnyAlarm)
        {
            _ = SetRedLightAsync(true);
        }
        // 全局从有报警 → 无报警：关闭红灯
        else if (wasAnyAlarm && !nowAnyAlarm)
        {
            _ = SetRedLightAsync(false);
        }
    }

    private async Task StopStationAsync(WorkPos workPos)
    {
        try
        {
            await _axisStopService.StopAllAxesAsync(workPos, emergency: false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[压力报警] 停止 {Station} 所有轴失败", workPos);
        }
    }

    private async Task SetRedLightAsync(bool on)
    {
        try
        {
            if (!_ioDevice.IsConnected)
            {
                _logger.Warning("[压力报警] IO 设备未连接，无法{State}红灯", on ? "打开" : "关闭");
                return;
            }

            var result = await _ioDevice.WriteOutputAsync(AllOutputs.TowerRed, on);
            if (!result.IsSuccess)
                _logger.Error("[压力报警] 设置红灯{State}失败: {Msg}", on ? "打开" : "关闭", result.Message);
            else
                _logger.Information("[压力报警] 红灯已{State}", on ? "打开" : "关闭");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "[压力报警] 设置红灯异常");
        }
    }

    private readonly record struct AlarmKey(IPressureSensor Sensor, PressureChannel Channel);
}
