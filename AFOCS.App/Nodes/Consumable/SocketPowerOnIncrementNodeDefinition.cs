using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.FlowNodeEditor.ViewModels;
using AFOCS.Framework.Modules.Toolbox;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Nodes.Consumable;

/// <summary>
/// 耗材加电次数 +1：将当前工位的加电座加电次数（SocketPowerOnCount）加 1 并保存。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.ConsumableSocketPowerOnIncrement", "耗材加电次数+1", "耗材")]
[ToolboxItem(typeof(NodeEditorDocumentViewModel), "耗材加电次数+1", "耗材")]
[method: ImportingConstructor]
public class SocketPowerOnIncrementNodeDefinition(
    IConfigService configService,
    ILogger logger) : NodeDefinitionBase, IExecutableNode
{
    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue(FlowExecutor.WorkPosKey, out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var config = await configService.LoadAsync<ConsumableConfig>() ?? new ConsumableConfig();
        var info = station == WorkPos.Right ? config.Right : config.Left;

        info.SocketPowerOnCount++;

        if (!await configService.SaveAsync(config))
            throw new InvalidOperationException("保存耗材配置失败");

        logger.Information("耗材加电次数 +1：工位 {WorkPos}，当前加电次数 {Count}", station, info.SocketPowerOnCount);
        return new Dictionary<string, object?>();
    }
}
