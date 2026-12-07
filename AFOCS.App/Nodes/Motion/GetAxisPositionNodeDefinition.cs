using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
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
/// 获取轴位置节点：选择轴，读取该轴当前位置并输出给下游节点。
/// 工位由入口节点传入（context["WorkPos"]），总线轴通过 GetPositionAsync 读取，
/// 雅克贝斯轴通过 PositionX/Y/Z 读取（单位：脉冲）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.GetAxisPosition", "获取轴位置", "运动")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "获取轴位置", "运动")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输出", 2)]
[method: ImportingConstructor]
public class GetAxisPositionNodeDefinition(IBusAxisDevice busAxisDevice,
    [ImportMany] IEnumerable<IAkribisMotion> akribisMotions,
    ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Position", "位置", NodePortType.Double, false)]
    [Category("输出")]
    public double Position
    {
        get;
        set => Set(ref field, value);
    }

    // ========== 配置属性 ==========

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

        double position;
        if (Axis.IsBusAxis())
        {
            var busId = Axis.ToBusAxisId(station);
            var posResult = await busAxisDevice.GetPositionAsync(busId);
            if (!posResult.IsSuccess)
                throw new InvalidOperationException($"{Axis.GetDescription()}: 读取位置失败: {posResult.Message}");
            position = posResult.Data;
        }
        else if (Axis.IsAkribisAxis())
        {
            var (instanceName, akAxis) = Axis.ToAkribis(station);
            var akribisInstances = akribisMotions.ToDictionary(m => m.GetType().Name);
            if (!akribisInstances.TryGetValue(instanceName, out var motion))
                throw new InvalidOperationException($"{Axis.GetDescription()}: 未找到控制器 {instanceName}");
            position = GetPosition(motion, akAxis);
        }
        else
        {
            throw new InvalidOperationException($"{Axis.GetDescription()}: 未知轴类型");
        }

        Position = position;
        logger.Information("获取轴位置节点：{Axis} = {Position}", Axis.GetDescription(), position);

        return new Dictionary<string, object?> { ["Position"] = position };
    }

    private static int GetPosition(IAkribisMotion motion, AkribisAxisId axis) => axis switch
    {
        AkribisAxisId.X => motion.PositionX,
        AkribisAxisId.Y => motion.PositionY,
        AkribisAxisId.Z => motion.PositionZ,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };
}
