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
/// 运动到固定示教点节点：按示教点配置中的轴位置，将各轴运动到目标绝对位置。
/// 通过示教点 Guid 定位（名称可重复、可改名，Guid 才是稳定标识）。
/// 示教点左右工位通用（名字与轴集合共用），坐标按<b>流程工位</b>（context["WorkPos"]）取各自的。
/// 总线轴使用定长运动（绝对模式），雅克贝斯轴使用绝对运动。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.MoveToTeachingPoint", "运动到示教点", "运动")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "运动到示教点", "运动")]
[CategoryOrder("基础", 0), 
 CategoryOrder("配置", 1), 
 CategoryOrder("输入", 2), 
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class MoveToTeachingPointNodeDefinition(IConfigService configService, IBusAxisDevice busAxisDevice, 
    [ImportMany] IEnumerable<IAkribisMotion> akdAkribisMotion)
    : NodeDefinitionBase, IExecutableNode, ICancellableExecutableNode
{
    [DisplayName("示教点")]
    [ItemsSource(typeof(TeachingPointItemsSource))]
    [Category("配置")]
    public Guid PointId
    {
        get;
        set => Set(ref field, value);
    }

    [DisplayName("速度")]
    [Description("运动速度，0 表示使用设备配置的默认速度；非 0 时使用此值作为最大速度")]
    [NodePort("Speed", "速度", NodePortType.Double, true)]
    [Category("输入")]
    public double Speed
    {
        get;
        set => Set(ref field, value);
    } = 0.0;

    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var akribisInstances = akdAkribisMotion.ToDictionary(m => m.GetType().Name);

        var config = await configService.LoadAsync<TeachingPointsConfig>();
        var point = config?.Points.FirstOrDefault(p => p.Id == PointId);
        if (point == null)
            throw new InvalidOperationException($"未找到示教点（Id: {PointId}），请重新选择");

        if (point.AxisKeys.Count == 0)
            throw new InvalidOperationException($"示教点 \"{point.Name}\" 没有关联轴");

        // 未示教的轴不能当作 0 用，否则会静默运动到 0 位
        var missing = point.GetMissingAxes(station);
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"示教点 \"{point.Name}\" 在{station.GetDescription()}尚未示教以下轴: " +
                string.Join("、", missing.Select(a => a.GetDescription())));

        var positions = point.GetPositions(station);
        var useCustomSpeed = Speed != 0;
        var tasks = point.AxisKeys
            .Select(axis => MoveSingleAxisAsync(axis, positions[axis], station, busAxisDevice, akribisInstances, Speed, useCustomSpeed, cancellationToken))
            .ToArray();

        var results = await Task.WhenAll(tasks);
        var errors = results.Where(r => r != null).Cast<string>().ToList();

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"运动失败: {string.Join("; ", errors)}");
        }
        return new Dictionary<string, object?>();
    }

    private static async Task<string?> MoveSingleAxisAsync(
        EAxis axis,
        double targetPos,
        WorkPos station,
        IBusAxisDevice busAxisDevice,
        IReadOnlyDictionary<string, IAkribisMotion> akribisInstances,
        double speed,
        bool useCustomSpeed,
        CancellationToken cancellationToken)
    {
        try
        {
            if (axis.IsBusAxis())
            {
                var busId = axis.ToBusAxisId(station);
                var moveResult = await busAxisDevice.MovePmoveAsync(busId, targetPos, posiMode: 1, maxVel: useCustomSpeed ? speed : null);
                return moveResult.IsSuccess ? null : $"{axis.GetDescription()}: {moveResult.Message}";
            }

            if (axis.IsAkribisAxis())
            {
                var (instanceName, akAxis) = axis.ToAkribis(station);
                if (!akribisInstances.TryGetValue(instanceName, out var motion))
                    return $"{axis.GetDescription()}: 未找到控制器 {instanceName}";

                var akResult = await motion.MoveAbsAsync(akAxis, (int)targetPos, speed: useCustomSpeed ? (int)speed : null, token: cancellationToken);
                return akResult.IsSuccess ? null : $"{axis.GetDescription()}: {akResult.Message}";
            }

            return $"{axis.GetDescription()}: 未知轴类型";
        }
        catch (Exception ex)
        {
            return $"{axis.GetDescription()}: {ex.Message}";
        }
    }
}