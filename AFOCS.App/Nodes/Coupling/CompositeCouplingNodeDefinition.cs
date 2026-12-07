using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Windows;
using AFOCS.App.Commands;
using AFOCS.App.Models;
using AFOCS.App.Services;
using AFOCS.App.ViewModels;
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
/// 复合耦合节点：按当前工位弹出普通（非模态）手柄窗口（仅包含耦合轴：耦合旋转轴 + 雅克贝斯耦合直线轴），
/// 窗口依附于对应工位的总览窗口（左工位 → 左工位总览，右工位 → 右工位总览），等待操作员手动对光。
/// 窗口底部提供「继续执行」与「抛料」两个按钮：
///   - 继续执行：关闭窗口，当前流程继续向下执行；
///   - 抛料：先取消当前逻辑流程，再执行生产信息中配置的「抛料流程」，然后关闭窗口并终止当前流程；
///   - 直接关闭窗口（右上角 X）：取消当前流程，不执行任何附加动作。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.CompositeCoupling", "复合耦合", "耦合")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "复合耦合", "耦合")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1),
 CategoryOrder("单轴耦合", 2)]
[method: ImportingConstructor]
public class CompositeCouplingNodeDefinition(
    IWindowManager windowManager,
    IToastService toastService,
    ILogger logger)
    : NodeDefinitionBase, ICancellableExecutableNode
{
    // ========== 配置属性 ==========

    [DisplayName("抛料流程地址")]
    [Description("点击「抛料」按钮时执行的流程文件地址（.nflow）")]
    [Editor(typeof(FlowFileEditor), typeof(FlowFileEditor))]
    [Category("配置")]
    public string DiscardFlowPath
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    // ========== 单轴耦合参数（弹窗「单轴耦合」按钮使用） ==========

    [DisplayName("单轴耦合模式")]
    [Description("选择 Rx 或 Tx 时，复耦弹窗显示「单轴耦合」按钮并执行对应单轴耦合扫描；None 不显示")]
    [ItemsSource(typeof(SingleAxisCouplingModeItemsSource))]
    [Category("单轴耦合")]
    public SingleAxisCouplingMode SingleAxisCouplingMode
    {
        get;
        set => Set(ref field, value);
    } = SingleAxisCouplingMode.None;

    [DisplayName("轴")]
    [ItemsSource(typeof(CouplingXYZAxisItemsSource))]
    [Category("单轴耦合")]
    public EAxis SingleAxisCouplingAxis
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CouplingLY;

    [DisplayName("通道1")]
    [Category("单轴耦合")]
    public int SingleChannel1
    {
        get;
        set => Set(ref field, value);
    } = 0;

    [DisplayName("通道2")]
    [Category("单轴耦合")]
    public int SingleChannel2
    {
        get;
        set => Set(ref field, value);
    } = 3;

    [DisplayName("发送通道")]
    [Description("单轴耦合扫描后发送到曲线图显示的通道号，逗号分隔（如 0,1,2,3）；留空表示全部发送")]
    [Category("单轴耦合")]
    public string SingleSendChannels
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    [DisplayName("负方向长度(脉冲)")]
    [Category("单轴耦合")]
    public int SingleNegativeLengthPulse
    {
        get;
        set => Set(ref field, value);
    } = 10240;

    [DisplayName("正方向长度(脉冲)")]
    [Category("单轴耦合")]
    public int SinglePositiveLengthPulse
    {
        get;
        set => Set(ref field, value);
    } = 10240;

    [DisplayName("步长(脉冲)")]
    [Category("单轴耦合")]
    public int SingleStepPulse
    {
        get;
        set => Set(ref field, value);
    } = 1024;

    [DisplayName("速度(脉冲/s)")]
    [Description("扫描移动速度，0 表示使用控制器默认速度（TX 单轴耦合必须 > 0）")]
    [Category("单轴耦合")]
    public int SingleSpeed
    {
        get;
        set => Set(ref field, value);
    } = 0;

    [DisplayName("延时(ms)")]
    [Description("每次移动后的采样延时，仅 RX 单轴耦合生效")]
    [Category("单轴耦合")]
    public int SingleDelayMs
    {
        get;
        set => Set(ref field, value);
    } = 18;

    [DisplayName("相邻通道间隙(um)")]
    [Category("单轴耦合")]
    public double SingleGapUm
    {
        get;
        set => Set(ref field, value);
    } = 200;

    [DisplayName("读取槽")]
    [Description("TX功率耦合实时读取的功率计槽号，逗号分隔（如 5,6）；各槽通道数组按槽号顺序展平合并为一个数组")]
    [Category("单轴耦合")]
    public string SingleSlots
    {
        get;
        set => Set(ref field, value);
    } = "5,6";

    // ========== 执行 ==========

    // 无取消令牌版本：执行引擎对可取消节点会调用带令牌版本，此处仅作兜底
    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        // 执行时才解析流程服务：IFlowExecutionService → INodeRegistry → [ImportMany]INodeDefinition（含本节点），
        // 若在构造函数注入会在 MEF 组合期形成循环依赖（NodeRegistry 收集节点 → 节点又依赖流程服务），故改为惰性获取。
        var flowExecutionService = IoC.Get<IFlowExecutionService>();

        // 抛料流程地址由本节点「抛料流程地址」配置属性直接指定
        var discardPath = DiscardFlowPath;

        // 确保当前工位的总览窗口已打开，复耦手柄窗口以其为 Owner 弹出
        Window? overviewWindow = station == WorkPos.Left
            ? await ViewLeftStationOverviewCommandHandler.EnsureWindowAsync()
            : await ViewRightStationOverviewCommandHandler.EnsureWindowAsync();

        // 弹出普通（非模态）手柄窗口（仅包含当前工位的耦合轴）
        var dialog = IoC.Get<CompositeCouplingDialogViewModel>();
        dialog.Station = station;

        // 单轴耦合模式由本节点配置，决定弹窗是否显示「单轴耦合」按钮
        dialog.SingleAxisCouplingSource = SingleAxisCouplingMode;
        dialog.CouplingAxis = SingleAxisCouplingAxis;
        dialog.Channel1 = SingleChannel1;
        dialog.Channel2 = SingleChannel2;
        dialog.SendChannels = SingleSendChannels;
        dialog.NegativeLengthPulse = SingleNegativeLengthPulse;
        dialog.PositiveLengthPulse = SinglePositiveLengthPulse;
        dialog.StepPulse = SingleStepPulse;
        dialog.Speed = SingleSpeed;
        dialog.DelayMs = SingleDelayMs;
        dialog.GapUm = SingleGapUm;
        dialog.Slots = SingleSlots;

        // 非模态窗口不阻塞 ShowWindowAsync，这里用 TaskCompletionSource 等待窗口关闭
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Window? dialogWindow = null;

        await windowManager.ShowWindowAsync(dialog);
        dialogWindow = dialog.GetView() as Window;
        if (dialogWindow != null)
        {
            if (overviewWindow != null)
                dialogWindow.Owner = overviewWindow; // 依附于总览窗口：跟随其层级 / 最小化
            dialogWindow.Topmost = true;
            dialogWindow.Closed += (_, _) => tcs.TrySetResult(true);
        }
        else
        {
            tcs.TrySetResult(true);
        }

        // 流程被外部取消（急停 / 取消）时自动关闭复耦窗口
        using var cancelRegistration = cancellationToken.Register(() =>
            Execute.OnUIThread(() => dialogWindow?.Close()));

        logger.Information(
            "复合耦合：{Station} 在总览窗口弹出耦合手柄窗口等待操作员操作", station == WorkPos.Left ? "左工位" : "右工位");
        await tcs.Task;
        cancelRegistration.Dispose();

        switch (dialog.Result)
        {
            case CompositeCouplingDialogResult.Continue:
                logger.Information("复合耦合：操作员选择继续执行");
                return new Dictionary<string, object?>();

            case CompositeCouplingDialogResult.Discard:
                logger.Information("复合耦合：操作员选择抛料，取消当前流程");
                flowExecutionService.CancelExecution(station, emergency: false);

                if (string.IsNullOrWhiteSpace(discardPath))
                {
                    logger.Warning("复合耦合：未配置抛料流程地址，仅取消当前流程");
                    toastService.ShowWarning("未配置「抛料流程地址」，已取消当前流程。\n请在复耦节点属性中配置抛料流程地址后重试。");
                }
                else
                {
                    logger.Information("复合耦合：执行抛料流程 {Path}", discardPath);
                    await flowExecutionService.ExecuteFlowAsync(discardPath, station, reportResult: false);
                }

                // 抛料完成后终止当前逻辑流程（不向下游传播）
                throw new OperationCanceledException(cancellationToken);

            default: // 直接关闭窗口（右上角 X）
                logger.Information("复合耦合：窗口被直接关闭，取消当前流程");
                flowExecutionService.CancelExecution(station, emergency: false);
                throw new OperationCanceledException(cancellationToken);
        }
    }
}

/// <summary>复耦弹窗「单轴耦合」按钮的扫描来源模式</summary>
public enum SingleAxisCouplingMode
{
    [Description("无")]
    None,

    [Description("RX单轴耦合")]
    Rx,

    [Description("TX单轴耦合")]
    Tx,

    [Description("TX功率耦合")]
    TxPower,
}

/// <summary>单轴耦合模式的属性面板下拉数据源</summary>
public class SingleAxisCouplingModeItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        foreach (var mode in Enum.GetValues<SingleAxisCouplingMode>())
            items.Add(mode, mode.GetDescription());
        return items;
    }
}
