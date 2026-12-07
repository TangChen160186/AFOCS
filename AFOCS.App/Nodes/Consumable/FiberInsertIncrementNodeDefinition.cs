using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.Devices.OpticalSwitch;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.FlowNodeEditor.ViewModels;
using AFOCS.Framework.Modules.Toolbox;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Nodes.Consumable;

/// <summary>
/// 耗材插拔次数 +1：根据当前工位光开关的口子状态，对对应跳线的插拔次数加 1 并保存。
/// 口子1（通道 0）→ 光纤1（跳线1）；口子2（通道 1）→ 光纤2（跳线2）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.ConsumableFiberInsertIncrement", "耗材插拔次数+1", "耗材")]
[ToolboxItem(typeof(NodeEditorDocumentViewModel), "耗材插拔次数+1", "耗材")]
[method: ImportingConstructor]
public class FiberInsertIncrementNodeDefinition(
    IOpticalSwitch opticalSwitch,
    IConfigService configService,
    ILogger logger) : NodeDefinitionBase, IExecutableNode
{
    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue(FlowExecutor.WorkPosKey, out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var config = await configService.LoadAsync<ConsumableConfig>() ?? new ConsumableConfig();
        var info = station == WorkPos.Right ? config.Right : config.Left;

        int channel = await ResolveJumperChannelAsync(station);

        if (channel == 0)
            info.Fiber1InsertCount++;
        else
            info.Fiber2InsertCount++;

        if (!await configService.SaveAsync(config))
            throw new InvalidOperationException("保存耗材配置失败");

        logger.Information(
            "耗材插拔次数 +1：工位 {WorkPos}，光开关口子 {Channel} → 跳线{Index}，当前次数 {Count}",
            station,
            channel,
            channel == 0 ? 1 : 2,
            channel == 0 ? info.Fiber1InsertCount : info.Fiber2InsertCount);
        return new Dictionary<string, object?>();
    }

    /// <summary>
    /// 解析当前工位光开关所在的口子（0=口子1，1=口子2）。
    /// 口子状态取当前工位跳线偏移配置中绑定的所有光开关组，要求它们状态一致。
    /// </summary>
    private async Task<int> ResolveJumperChannelAsync(WorkPos station)
    {
        if (!opticalSwitch.IsConnected)
            throw new InvalidOperationException("光开关未连接，请先在设备配置中连接");

        // 收集当前工位跳线偏移配置中绑定的光开关组（与光开关切换节点保持一致）
        var configType = station == WorkPos.Right ? typeof(JumperOffsetConfigRight) : typeof(JumperOffsetConfigLeft);
        var loaded = await configService.LoadAsync(configType);
        var jumperConfig = loaded as JumperOffsetConfig;
        var boundGroups = CollectBoundGroups(jumperConfig);
        if (boundGroups.Count == 0)
            throw new InvalidOperationException("当前工位未绑定光开关组，无法判断当前跳线");

        var statusResult = await opticalSwitch.GetAllChannelStatusAsync();
        if (!statusResult.IsSuccess || statusResult.Data is not { } status)
            throw new InvalidOperationException($"读取光开关当前状态失败: {statusResult.Message}");

        var channels = new HashSet<int>();
        foreach (var group in boundGroups)
        {
            if (status.TryGetValue(group, out var c) && c is 0 or 1)
                channels.Add(c);
        }

        if (channels.Count == 0)
            throw new InvalidOperationException("未读取到绑定光开关组的有效通道状态");

        if (channels.Count > 1)
            throw new InvalidOperationException(
                $"光开关组通道状态不一致（组 {string.Join(",", boundGroups.OrderBy(g => g))}），无法判断当前跳线");

        return channels.First();
    }

    /// <summary>收集跳线偏移配置中绑定过的光开关组号（1-16，去重）</summary>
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
}
