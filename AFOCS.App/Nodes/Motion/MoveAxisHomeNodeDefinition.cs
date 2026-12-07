using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Motion;

/// <summary>
/// 轴回零节点：选择轴（工位由入口节点传入 context["WorkPos"]），执行回零。
/// 总线轴使用 MoveHomeAsync，雅克贝斯轴使用 HomeAsync。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.MoveAxisHome", "轴回零", "回零")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "轴回零", "回零")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1),
 CategoryOrder("输入", 2), 
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class MoveAxisHomeNodeDefinition(
    IBusAxisDevice busAxisDevice,
    [ImportMany] IEnumerable<IAkribisMotion> akribisMotions)
    : NodeDefinitionBase, IExecutableNode, ICancellableExecutableNode
{
    [DisplayName("轴")]
    [ItemsSource(typeof(AxisItemsSource))]
    [Category("配置")]
    public EAxis Axis
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CouplingLThetaX;

    [DisplayName("回零超时时间")]
    [Category("配置")]
    public int HomeTimeout
    {
        get;
        set => Set(ref field, value);
    } = 0;
    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        string? error;
        if (Axis.IsBusAxis())
        {
            var busId = Axis.ToBusAxisId(station);
            var result = await busAxisDevice.MoveHomeAsync(busId,timeoutMs: HomeTimeout);
            error = result.IsSuccess ? null : result.Message;
        }
        else if (Axis.IsAkribisAxis())
        {
            var (instanceName, akAxis) = Axis.ToAkribis(station);
            var akribisInstances = akribisMotions.ToDictionary(m => m.GetType().Name);
            if (!akribisInstances.TryGetValue(instanceName, out var motion))
            {
                error = $"{Axis.GetDescription()}: 未找到控制器 {instanceName}";
            }
            else
            {
                var result = await motion.HomeAsync(akAxis, HomeTimeout, cancellationToken);
                error = result.IsSuccess ? null : result.Message;
            }
        }
        else
        {
            error = $"{Axis.GetDescription()}: 未知轴类型";
        }

        if (error != null)
        {
            throw new InvalidOperationException($"回零失败: {error}");
        }
        return new Dictionary<string, object?>();
    }
}
