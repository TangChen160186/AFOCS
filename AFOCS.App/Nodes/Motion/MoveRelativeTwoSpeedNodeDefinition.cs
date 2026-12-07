using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Motion;

/// <summary>
/// 分段速度相对运动节点：把总距离按比例（0~1）分成两段，第一段用速度1、第二段用速度2做相对运动。
/// 工位由入口节点传入（context["WorkPos"]），总线轴使用定长运动（posiMode=0 相对模式），
/// 雅克贝斯轴使用相对运动接口。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.MoveRelativeTwoSpeed", "分段速度相对运动", "运动")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "分段速度相对运动", "运动")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1),
 CategoryOrder("输入", 2),
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class MoveRelativeTwoSpeedNodeDefinition(IBusAxisDevice busAxisDevice,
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

    [DisplayName("距离")]
    [NodePort("Distance", "距离", NodePortType.Double, true)]
    [Category("输入")]
    public double Distance
    {
        get;
        set => Set(ref field, value);
    } = 100000.0;

    [DisplayName("分段比例")]
    [Description("第一段距离占总距离的比例（0~1），例如 0.3 表示前 30% 用第一段速度，后 70% 用第二段速度")]
    [NodePort("SplitRatio", "分段比例", NodePortType.Double, true)]
    [Category("输入")]
    public double SplitRatio
    {
        get;
        set => Set(ref field, value);
    } = 0.5;

    [DisplayName("第一段速度")]
    [NodePort("Speed1", "第一段速度", NodePortType.Double, true)]
    [Category("输入")]
    public double Speed1
    {
        get;
        set => Set(ref field, value);
    } = 500.0;

    [DisplayName("第二段速度")]
    [NodePort("Speed2", "第二段速度", NodePortType.Double, true)]
    [Category("输入")]
    public double Speed2
    {
        get;
        set => Set(ref field, value);
    } = 200.0;

    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var ratio = Math.Clamp(SplitRatio, 0.0, 1.0);
        var seg1 = Distance * ratio;
        var seg2 = Distance - seg1;

        string? error = null;
        if (Axis.IsBusAxis())
        {
            var busId = Axis.ToBusAxisId(station);
            if (seg1 != 0)
            {
                var r1 = await busAxisDevice.MovePmoveAsync(busId, seg1, posiMode: 0, maxVel: Speed1);
                if (!r1.IsSuccess) { error = r1.Message; }
            }
            if (error == null && seg2 != 0)
            {
                var r2 = await busAxisDevice.MovePmoveAsync(busId, seg2, posiMode: 0, maxVel: Speed2);
                if (!r2.IsSuccess) { error = r2.Message; }
            }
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
                if (seg1 != 0)
                {
                    var r1 = await motion.MoveRelativeAsync(akAxis, (int)seg1, speed: (int)Speed1, token: cancellationToken);
                    if (!r1.IsSuccess) { error = r1.Message; }
                }
                if (error == null && seg2 != 0)
                {
                    var r2 = await motion.MoveRelativeAsync(akAxis, (int)seg2, speed: (int)Speed2, token: cancellationToken);
                    if (!r2.IsSuccess) { error = r2.Message; }
                }
            }
        }
        else
        {
            error = $"{Axis.GetDescription()}: 未知轴类型";
        }

        if (error != null)
        {
            throw new InvalidOperationException($"运动失败: {error}");
        }
        return new Dictionary<string, object?>();
    }
}
