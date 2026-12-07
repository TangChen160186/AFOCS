using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Models;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.IspBoard;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Coupling;

/// <summary>
/// RX 回字找光节点：以当前位置为中心，按方形螺旋（回字形）路径在 X/Y 两轴上逐点扫描，
/// 每点读取 ISP 板 RSP，记录目标通道最大 RSP 对应的坐标（相对起点的脉冲），
/// 扫描结束后可选择移动到最大点或回到起点。
/// 输出：MaxX（最大点 X，脉冲）、MaxY（最大点 Y，脉冲）、MaxValue（最大 RSP）。
/// 工位由入口节点传入（context["WorkPos"]）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.RxSquareSpiralCoupling", "RX回字找光", "耦合")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "RX回字找光", "耦合")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输出", 2)]
[method: ImportingConstructor]
public class RxSquareSpiralCouplingNodeDefinition(
    IIspBoardDevice ispBoard,
    ILogger logger,
    [ImportMany] IEnumerable<IAkribisMotion> akribisMotions)
    : NodeDefinitionBase, IExecutableNode, ICancellableExecutableNode
{
    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("MaxX", "最大点X(脉冲)", NodePortType.Double, false)]
    [Category("输出")]
    public double MaxX { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("MaxY", "最大点Y(脉冲)", NodePortType.Double, false)]
    [Category("输出")]
    public double MaxY { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("MaxValue", "最大RSP", NodePortType.Double, false)]
    [Category("输出")]
    public double MaxValue { get; set; }

    // ========== 配置属性 ==========

    [DisplayName("轴1(X)")]
    [ItemsSource(typeof(CouplingXYAxisItemsSource))]
    [Category("配置")]
    public EAxis Axis1 { get; set; } = EAxis.CouplingLX;

    [DisplayName("轴2(Y)")]
    [ItemsSource(typeof(CouplingXYAxisItemsSource))]
    [Category("配置")]
    public EAxis Axis2 { get; set; } = EAxis.CouplingLY;

    [DisplayName("目标通道")]
    [Description("用于定位最大 RSP 的通道号，逗号分隔（如 0,1,2,3）；留空表示取全部通道的最大值")]
    [Category("配置")]
    public string TargetChannels { get; set; } = string.Empty;

    [DisplayName("步长(脉冲)")]
    [Description("回字路径相邻两圈的间距，也是采样点间距")]
    [Category("配置")]
    public int StepPulse { get; set; } = 2048;

    [DisplayName("最大扫描半径(脉冲)")]
    [Description("扫描覆盖 ±半径 的方形区域")]
    [Category("配置")]
    public int MaxRadiusPulse { get; set; } = 20480;

    [DisplayName("速度(脉冲/s)")]
    [Description("扫描移动速度，0 表示使用控制器默认速度")]
    [Category("配置")]
    public int Speed { get; set; } = 204800;

    [DisplayName("延时(ms)")]
    [Category("配置")]
    public int DelayMs { get; set; } = 18;

    [DisplayName("扫描后移动到最大点")]
    [Description("扫描结束后是否移动到最大 RSP 点；关闭则回到扫描起点")]
    [Category("配置")]
    public bool MoveToMaxPoint { get; set; } = true;

    [DisplayName("目标值提前停止")]
    [Description("启用后，扫描过程中任一目标通道的 RSP 达到目标值即立即停止")]
    [Category("配置")]
    public bool StopOnTarget { get; set; } = true;

    [DisplayName("目标值(RSP)")]
    [Description("达到该值立即停止扫描；仅当「目标值提前停止」启用时生效")]
    [Category("配置")]
    public double TargetValue { get; set; } = 0.8;

    // ========== 执行 ==========

    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        if (!Axis1.IsAkribisAxis() || !Axis2.IsAkribisAxis())
            throw new InvalidOperationException("RX回字找光仅支持雅克贝斯耦合直线轴");
        if (Axis1 == Axis2)
            throw new InvalidOperationException("轴1 与 轴2 不能相同");

        var (instance1, ak1) = Axis1.ToAkribis(station);
        var (instance2, ak2) = Axis2.ToAkribis(station);
        if (instance1 != instance2)
            throw new InvalidOperationException(
                $"轴1({Axis1.GetDescription()}) 与 轴2({Axis2.GetDescription()}) 必须属于同一控制器");

        var instances = akribisMotions.ToDictionary(m => m.GetType().Name);
        if (!instances.TryGetValue(instance1, out var motion))
            throw new InvalidOperationException($"{Axis1.GetDescription()}: 未找到控制器 {instance1}");

        if (StepPulse <= 0)
            throw new InvalidOperationException("步长必须大于 0");
        if (MaxRadiusPulse <= 0)
            throw new InvalidOperationException("最大扫描半径必须大于 0");

        int startX = GetPosition(motion, ak1);
        int startY = GetPosition(motion, ak2);
        var targetChannels = ParseChannelList(TargetChannels);

        var points = SquareSpiralPath.Build(MaxRadiusPulse, StepPulse);

        int bestX = 0, bestY = 0;
        double bestValue = double.MinValue;
        bool found = false;
        int curX = startX, curY = startY;

        // 扫描读取 RSP 期间，停掉后台轮询（MPD/RSP/IPSN 的所有读取）
        bool wasMonitoring = ispBoard.IsMonitoring(station);
        if (wasMonitoring)
            ispBoard.StopMonitoring(station);

        try
        {
            foreach (var (cx, cy) in points)
            {
                int absX = startX + cx * StepPulse;
                int absY = startY + cy * StepPulse;

                // 回字走边时每次只有一个轴变化，只移动变化的轴以节省时间
                if (absX != curX)
                {
                    var mr = await motion.MoveAbsAsync(ak1, absX, Speed > 0 ? Speed : null, token: cancellationToken);
                    if (!mr.IsSuccess)
                        throw new InvalidOperationException($"{Axis1.GetDescription()} 移动到 {absX} 失败: {mr.Message}");
                    curX = absX;
                }
                if (absY != curY)
                {
                    var mr = await motion.MoveAbsAsync(ak2, absY, Speed > 0 ? Speed : null, token: cancellationToken);
                    if (!mr.IsSuccess)
                        throw new InvalidOperationException($"{Axis2.GetDescription()} 移动到 {absY} 失败: {mr.Message}");
                    curY = absY;
                }

                if (DelayMs > 0)
                    await Task.Delay(DelayMs, cancellationToken);

                var readResult = await ispBoard.ReadRspAsync(station);
                if (!readResult.IsSuccess || readResult.Data is not { Length: > 0 } data)
                    continue;

                var valid = data.Where(e => e.RspValue != 0 && e.RspValue < 2).ToArray();
                if (valid.Length == 0)
                    continue;

                var selected = targetChannels.Length == 0
                    ? valid
                    : valid.Where(e => targetChannels.Contains(e.Channel)).ToArray();
                if (selected.Length == 0)
                    continue;

                double v = selected.Max(e => e.RspValue);
                bool reached = StopOnTarget && selected.Any(e => e.RspValue >= TargetValue);

                if (reached || v > bestValue)
                {
                    bestValue = v;
                    bestX = cx * StepPulse;
                    bestY = cy * StepPulse;
                    found = true;
                }

                if (reached)
                {
                    logger.Information("RX回字找光：命中目标值 {Target}，提前停止于 ({X},{Y})脉冲", TargetValue, bestX, bestY);
                    break;
                }
            }
        }
        finally
        {
            // 恢复后台轮询
            if (wasMonitoring)
                await ispBoard.StartMonitoring(station);

            // 扫描结束（含异常）移动到最大点或回到起点；取消时保持原位，避免停轴后再次运动
            if (!cancellationToken.IsCancellationRequested)
            {
                int retX = MoveToMaxPoint ? startX + bestX : startX;
                int retY = MoveToMaxPoint ? startY + bestY : startY;
                await motion.MoveAbsAsync(ak1, retX, Speed > 0 ? Speed : null);
                await motion.MoveAbsAsync(ak2, retY, Speed > 0 ? Speed : null);
            }
        }

        if (!found)
            throw new InvalidOperationException("RX回字找光：扫描过程中未读到有效 RSP 数据");

        MaxX = bestX;
        MaxY = bestY;
        MaxValue = bestValue;
        logger.Information("RX回字找光：最大点=({X},{Y})脉冲, 最大RSP={V:F4}", bestX, bestY, bestValue);

        return new Dictionary<string, object?>
        {
            ["MaxX"] = bestX,
            ["MaxY"] = bestY,
            ["MaxValue"] = bestValue,
        };
    }

    private static int GetPosition(IAkribisMotion motion, AkribisAxisId axis) => axis switch
    {
        AkribisAxisId.X => motion.PositionX,
        AkribisAxisId.Y => motion.PositionY,
        AkribisAxisId.Z => motion.PositionZ,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    /// <summary>解析「目标通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示全部通道</summary>
    private static int[] ParseChannelList(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        return text
            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 0)
            .Distinct()
            .ToArray();
    }
}
