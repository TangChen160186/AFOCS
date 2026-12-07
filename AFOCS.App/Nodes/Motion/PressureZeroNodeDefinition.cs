using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Devices.PressureSensor;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.FlowNodeEditor.ViewModels;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Motion;

/// <summary>
/// 压力清零节点：对指定压力传感器执行清零操作（ZeroAllAsync）。
/// 工位由入口节点传入（context["WorkPos"]）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.PressureZero", "压力清零", "压力")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "压力清零", "压力")]
[CategoryOrder("配置", 0)]
[method: ImportingConstructor]
public class PressureZeroNodeDefinition(
    ILogger logger,
    [ImportMany] IEnumerable<IPressureSensor> pressureSensors)
    : NodeDefinitionBase, IExecutableNode
{
    [DisplayName("压力传感器")]
    [Description("选择要清零的压力传感器类型")]
    [ItemsSource(typeof(PressureSensorTypeItemsSource))]
    [Category("配置")]
    public PressureSensorType SensorType
    {
        get;
        set => Set(ref field, value);
    } = PressureSensorType.LeftCoupling;

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var sensor = pressureSensors.FirstOrDefault(e => e.WorkPos == station && e.SensorType == SensorType);
        if (sensor == null)
            throw new InvalidOperationException(
                $"未找到匹配的压力传感器: {SensorType.GetDescription()}, 工位={station}");

        var result = await sensor.ZeroAllAsync();
        if (!result.IsSuccess)
            throw new InvalidOperationException($"压力清零失败: {result.Message}");

        logger.Information("压力清零完成: {SensorType}, 工位={Station}", SensorType.GetDescription(), station);
        return new Dictionary<string, object?>();
    }
}
