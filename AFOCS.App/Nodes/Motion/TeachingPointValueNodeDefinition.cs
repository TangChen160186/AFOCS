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
/// 示教点坐标节点：选择一个示教点并指定轴，输出该轴在示教点中的坐标值给下游节点。
/// 通过示教点 Guid 定位（名称可重复、可改名，Guid 才是稳定标识）。
/// 坐标按<b>流程工位</b>（context["WorkPos"]）取对应工位的值。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.TeachingPointValue", "示教点坐标", "运动")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "示教点坐标", "运动")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class TeachingPointValueNodeDefinition(IConfigService configService, ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Value", "坐标值", NodePortType.Double, false)]
    [Category("输出")]
    public double Value
    {
        get;
        set => Set(ref field, value);
    }
    // ========== 配置属性 ==========

    [DisplayName("示教点")]
    [ItemsSource(typeof(TeachingPointItemsSource))]
    [Category("配置")]
    public Guid PointId
    {
        get;
        set => Set(ref field, value);
    }

    [DisplayName("轴")]
    [ItemsSource(typeof(AxisItemsSource))]
    [Category("配置")]
    public EAxis Axis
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
        var point = config?.Points.FirstOrDefault(p => p.Id == PointId);
        if (point == null)
            throw new InvalidOperationException($"示教点坐标节点：未找到示教点（Id: {PointId}），请重新选择");

        if (!point.GetPositions(station).TryGetValue(Axis, out var value))
            throw new InvalidOperationException(
                $"示教点坐标节点：示教点 \"{point.Name}\" 在{station.GetDescription()}未示教轴 {Axis.GetDescription()} 的坐标");

        Value = value;
        logger.Information("示教点坐标节点：{Point}（{Station}） 的 {Axis} = {Value}",
            point.Name, station, Axis.GetDescription(), value);

        return new Dictionary<string, object?> { ["Value"] = value };
    }
}
