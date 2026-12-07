using System.ComponentModel.Composition;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.Devices.OpticalSwitch;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Serilog;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.OpticalSwitch;

/// <summary>光开关口子编号</summary>
public enum OpticalSwitchChannel
{
    Channel1 = 0,
    Channel2 = 1,
}

/// <summary>
/// 光开关切换节点：根据左右工位跳线偏移配置中绑定的组，把每组切换到当前口子的相反状态，
/// 并在切换后按组把对应跳线 offset 写入左右工位功率计。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.OpticalSwitch", "光开关切换", "设备")]
[Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "光开关切换", "设备")]
public class OpticalSwitchNodeDefinition : NodeDefinitionBase, IExecutableNode
{
    private readonly IOpticalSwitch _opticalSwitch;
    private readonly ILogger _logger;
    private readonly IConfigService _configService;
    private readonly IEnumerable<IOpticalPowerMeter> _meters;

    [ImportingConstructor]
    public OpticalSwitchNodeDefinition(
        IOpticalSwitch opticalSwitch,
        ILogger logger,
        IConfigService configService,
        [ImportMany] IEnumerable<IOpticalPowerMeter> meters)
    {
        _opticalSwitch = opticalSwitch;
        _logger = logger;
        _configService = configService;
        _meters = meters;
    }

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!_opticalSwitch.IsConnected)
            throw new InvalidOperationException("光开关未连接，请先在设备配置中连接");

        if (!context.TryGetValue(FlowExecutor.WorkPosKey, out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        // 按当前工位取对应的跳线偏移配置（左工位用 Left，右工位用 Right）
        var configType = station == WorkPos.Right ? typeof(JumperOffsetConfigRight) : typeof(JumperOffsetConfigLeft);
        var loaded = await _configService.LoadAsync(configType);
        var config = loaded as JumperOffsetConfig;

        // 只收集当前工位跳线偏移配置中绑定的光开关组号（去重）
        var boundGroups = CollectBoundGroups(config);
        if (boundGroups.Count == 0)
        {
            _logger.Information("光开关切换：工位 {WorkPos} 配置中未绑定任何组，跳过", station);
            return new Dictionary<string, object?>();
        }

        // 读取所有组的当前口子状态
        var statusResult = await _opticalSwitch.GetAllChannelStatusAsync();
        if (!statusResult.IsSuccess || statusResult.Data is not { } currentStatus)
            throw new InvalidOperationException($"读取光开关当前状态失败: {statusResult.Message}");

        var groups = new List<int>();
        var channels = new List<int>();
        foreach (var group in boundGroups.OrderBy(g => g))
        {
            if (!currentStatus.TryGetValue(group, out var currentChannel))
            {
                _logger.Warning("光开关切换：未读取到组 {Group} 的当前状态，跳过", group);
                continue;
            }

            if (currentChannel is not (0 or 1))
            {
                _logger.Warning("光开关切换：组 {Group} 当前状态异常 {Channel}，跳过", group, currentChannel);
                continue;
            }

            int targetChannel = 1 - currentChannel; // 切到相反口子
            groups.Add(group);
            channels.Add(targetChannel);
        }

        if (groups.Count == 0)
        {
            _logger.Information("光开关切换：没有需要切换的组，跳过");
            return new Dictionary<string, object?>();
        }

        var result = await _opticalSwitch.SwitchChannelAsync(groups.ToArray(), channels.ToArray());
        if (!result.IsSuccess || result.Data != true)
        {
            var errInfo = $"光开关切换失败: {result.Message}";
            _logger.Error(errInfo);
            throw new InvalidOperationException(errInfo);
        }

        _logger.Information("光开关切换：工位 {WorkPos} {Count} 组切换成功", station, groups.Count);

        await ApplyOffsetsAsync(station, config!, groups, channels);

        return new Dictionary<string, object?>();
    }

    /// <summary>收集当前工位跳线偏移配置中绑定过的光开关组号（1-16，去重）</summary>
    private static HashSet<int> CollectBoundGroups(JumperOffsetConfig? config)
    {
        var result = new HashSet<int>();
        if (config?.Slots is not { Count: > 0 })
            return result;

        foreach (var slot in config.Slots)
        {
            foreach (var ch in slot.Channels)
            {
                if (ch.OpticalSwitchGroup is >= 1 and <= 16)
                    result.Add(ch.OpticalSwitchGroup);
            }
        }
        return result;
    }

    /// <summary>
    /// 切换成功后，按组把对应跳线 offset（= 产品发光功率 − 跳线实际功率）写入当前工位功率计。
    /// 口子1 → 跳线1 功率，口子2 → 跳线2 功率；光源槽位不写入 offset。
    /// </summary>
    private async Task ApplyOffsetsAsync(WorkPos station, JumperOffsetConfig config, List<int> groups, List<int> channels)
    {
        var meter = _meters.FirstOrDefault(m => m.WorkPos == station);
        if (meter == null)
        {
            _logger.Warning("光开关切换：未找到工位 {WorkPos} 的功率计，跳过 offset 设置", station);
            return;
        }

        for (int i = 0; i < groups.Count; i++)
        {
            int group = groups[i];
            int channel = channels[i];

            foreach (var slot in config.Slots)
            {
                // 光源槽位作为 RSP 参考光源，不写入 offset（其 ProductPower 无需填写）
                if (slot.SlotType == OpticalChannelType.LightSource)
                    continue;

                foreach (var ch in slot.Channels)
                {
                    if (ch.OpticalSwitchGroup != group) continue;

                    double power = channel == (int)OpticalSwitchChannel.Channel1
                        ? ch.Jumper1Power
                        : ch.Jumper2Power;
                    double offset = ch.ProductPower - power;

                    var setResult = await meter.SetOpmOffsetAsync(slot.SlotNumber, ch.ChannelNumber, offset);
                    if (!setResult.IsSuccess)
                        throw new InvalidOperationException(
                            $"设置光开关组{group}偏移失败(工位{station} 槽位{slot.SlotNumber} 通道{ch.ChannelNumber}): {setResult.Message}");
                }
            }
        }
    }
}
