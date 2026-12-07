using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Globalization;
using System.Text.Json.Serialization;
using AFOCS.App.Services.CouplingRecord;
using AFOCS.Devices.IspBoard;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Data;

/// <summary>
/// 写入耦合数据节点：把输入值记录到本地 Excel 的指定 (批次, 通道, 字段) 单元格。
/// 批次来自流程执行器（每次执行流程生成一个新批次），SN 在节点执行时从 ISP 板卡实时读取（IPSN），
/// 通道 / 字段从「耦合数据记录」配置中选择。工位由入口节点传入（context["WorkPos"]）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.WriteCouplingData", "写入耦合数据", "数据")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "写入耦合数据", "数据")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2)]
[method: ImportingConstructor]
public class WriteCouplingDataNodeDefinition(
    ICouplingRecordService recordService,
    IIspBoardDevice ispBoard,
    ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输入端口 ==========

    [JsonIgnore]
    [Browsable(false)]
    [NodePort("Value", "值", NodePortType.Double, true)]
    [Category("输入")]
    public double Value { get; set; }

    // ========== 配置属性 ==========

    [DisplayName("通道")]
    [Description("要写入的行通道（与 SN 共同决定 Excel 行）")]
    [ItemsSource(typeof(CouplingChannelItemsSource))]
    [Category("配置")]
    public Guid ChannelId { get; set; }

    [DisplayName("字段")]
    [Description("要写入的列（自定义表头）")]
    [ItemsSource(typeof(CouplingColumnItemsSource))]
    [Category("配置")]
    public Guid ColumnId { get; set; }

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (ChannelId == Guid.Empty)
            throw new InvalidOperationException("写入耦合数据节点：未选择通道");
        if (ColumnId == Guid.Empty)
            throw new InvalidOperationException("写入耦合数据节点：未选择字段");

        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        if (!context.TryGetValue(FlowExecutor.RunIdKey, out var runIdObj) || runIdObj is not string runId || string.IsNullOrWhiteSpace(runId))
            throw new InvalidOperationException("写入耦合数据节点：流程上下文缺少批次号（CouplingRunId）");

        var snResult = await ispBoard.ReadIpsnAsync(station);
        if (!snResult.IsSuccess)
            throw new InvalidOperationException($"写入耦合数据节点：读取板卡 SN 失败，{snResult.Message}");

        var sn = snResult.Data?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sn))
            throw new InvalidOperationException("写入耦合数据节点：板卡 SN 为空");

        var valueText = Value.ToString(CultureInfo.InvariantCulture);
        recordService.WriteCell(station, runId, sn, ChannelId, ColumnId, valueText);
        logger.Information("写入耦合数据节点：批次={RunId} SN={Sn} 通道={ChannelId} 字段={ColumnId} = {Value}",
            runId, sn, ChannelId, ColumnId, valueText);

        return new Dictionary<string, object?>();
    }
}
