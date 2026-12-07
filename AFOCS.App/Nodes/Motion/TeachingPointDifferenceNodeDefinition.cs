using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Models;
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
/// 示教点差值节点：选择两个示教点并分别指定轴，输出两轴坐标值相减的结果给下游节点。
/// 结果 = 示教点1的轴1坐标值 - 示教点2的轴2坐标值。
/// 通过示教点 Guid 定位（名称可重复、可改名，Guid 才是稳定标识）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.TeachingPointDifference", "示教点差值", "运动")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "示教点差值", "运动")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class TeachingPointDifferenceNodeDefinition(IConfigService configService, ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Value", "差值", NodePortType.Double, false)]
    [Category("输出")]
    public double Value
    {
        get;
        set => Set(ref field, value);
    }

    // ========== 配置属性 ==========

    [DisplayName("示教点1")]
    [ItemsSource(typeof(TeachingPointItemsSource))]
    [Category("配置")]
    public Guid PointA
    {
        get;
        set => Set(ref field, value);
    }

    [DisplayName("轴1")]
    [ItemsSource(typeof(AxisItemsSource))]
    [Category("配置")]
    public EAxis AxisA
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CouplingLZ;

    [DisplayName("示教点2")]
    [ItemsSource(typeof(TeachingPointItemsSource))]
    [Category("配置")]
    public Guid PointB
    {
        get;
        set => Set(ref field, value);
    }

    [DisplayName("轴2")]
    [ItemsSource(typeof(AxisItemsSource))]
    [Category("配置")]
    public EAxis AxisB
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CouplingLZ;

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var config = await configService.LoadAsync<TeachingPointsConfig>();
        var pointA = config?.Points.FirstOrDefault(p => p.Id == PointA);
        if (pointA == null)
            throw new InvalidOperationException($"示教点差值节点：未找到示教点1（Id: {PointA}），请重新选择");

        var pointB = config?.Points.FirstOrDefault(p => p.Id == PointB);
        if (pointB == null)
            throw new InvalidOperationException($"示教点差值节点：未找到示教点2（Id: {PointB}），请重新选择");

        if (!pointA.GetPositions(station).TryGetValue(AxisA, out var valueA))
            throw new InvalidOperationException(
                $"示教点差值节点：示教点 \"{pointA.Name}\" 在{station.GetDescription()}未示教轴 {AxisA.GetDescription()} 的坐标");

        if (!pointB.GetPositions(station).TryGetValue(AxisB, out var valueB))
            throw new InvalidOperationException(
                $"示教点差值节点：示教点 \"{pointB.Name}\" 在{station.GetDescription()}未示教轴 {AxisB.GetDescription()} 的坐标");

        Value = valueA - valueB;
        logger.Information("示教点差值节点（{Station}）：{PointA}.{AxisA} - {PointB}.{AxisB} = {Value}",
            station, pointA.Name, AxisA.GetDescription(), pointB.Name, AxisB.GetDescription(), Value);

        return new Dictionary<string, object?> { ["Value"] = Value };
    }
}
