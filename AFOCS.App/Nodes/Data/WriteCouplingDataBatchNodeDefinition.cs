using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Globalization;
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

/// <summary>批量写入耦合数据节点中的一个通道条目：通道 + 值（值运行时由输入端口写入）。</summary>
public class ChannelValueEntry
{
    [DisplayName("通道")]
    [ItemsSource(typeof(CouplingChannelItemsSource))]
    public Guid ChannelId { get; set; }

    [DisplayName("值")]
    public double Value { get; set; }
}

/// <summary>
/// 批量写入耦合数据节点：一次执行把多个通道的值写入本地 Excel 的同一字段列。
/// 批次来自流程执行器（每次执行流程生成一个新批次），SN 在节点执行时从 ISP 板卡实时读取一次（IPSN）；
/// 字段列由「字段」属性统一指定，每个通道条目自动生成一个输入端口（值1、值2…），输入端口数量随列表增删动态变化。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.WriteCouplingDataBatch", "批量写入耦合数据", "数据")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "批量写入耦合数据", "数据")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2)]
public class WriteCouplingDataBatchNodeDefinition
    : NodeDefinitionBase, IExecutableNode, IDynamicInputPortNode
{
    private readonly ICouplingRecordService _recordService;
    private readonly IIspBoardDevice _ispBoard;
    private readonly ILogger _logger;

    private ObservableCollection<ChannelValueEntry> _channels = [];

    [DisplayName("通道列表")]
    [Description("要写入的通道与值；增删集合项会同步增删输入端口（每个条目一个值输入端口）")]
    [Category("输入")]
    public ObservableCollection<ChannelValueEntry> Channels
    {
        get => _channels;
        set
        {
            _channels.CollectionChanged -= OnChannelsChanged;
            _channels = value ?? [];
            _channels.CollectionChanged += OnChannelsChanged;
            DynamicInputsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [DisplayName("字段")]
    [Description("所有通道写入的同一列（自定义表头）")]
    [ItemsSource(typeof(CouplingColumnItemsSource))]
    [Category("配置")]
    public Guid ColumnId { get; set; }

    [ImportingConstructor]
    public WriteCouplingDataBatchNodeDefinition(
        ICouplingRecordService recordService,
        IIspBoardDevice ispBoard,
        ILogger logger)
    {
        _recordService = recordService;
        _ispBoard = ispBoard;
        _logger = logger;
        _channels.CollectionChanged += OnChannelsChanged;
    }

    // ========== IDynamicInputPortNode ==========

    public int DynamicInputCount => Channels.Count;

    public event EventHandler? DynamicInputsChanged;

    public INodePortDefinition GetInputPort(int index)
        => new PortDefinition($"Value{index}", $"值{index + 1}", NodePortType.Double);

    public bool TrySetInputValue(string portName, object? value)
    {
        if (!portName.StartsWith("Value", StringComparison.Ordinal)) return false;
        if (!int.TryParse(portName["Value".Length..], out var index)) return false;
        if (index < 0 || index >= Channels.Count) return false;

        Channels[index].Value = Convert.ToDouble(value);
        return true;
    }

    private void OnChannelsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => DynamicInputsChanged?.Invoke(this, EventArgs.Empty);

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (ColumnId == Guid.Empty)
            throw new InvalidOperationException("批量写入耦合数据节点：未选择字段");

        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        if (!context.TryGetValue(FlowExecutor.RunIdKey, out var runIdObj) || runIdObj is not string runId || string.IsNullOrWhiteSpace(runId))
            throw new InvalidOperationException("批量写入耦合数据节点：流程上下文缺少批次号（CouplingRunId）");

        var snResult = await _ispBoard.ReadIpsnAsync(station);
        if (!snResult.IsSuccess)
            throw new InvalidOperationException($"批量写入耦合数据节点：读取板卡 SN 失败，{snResult.Message}");

        var sn = snResult.Data?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sn))
            throw new InvalidOperationException("批量写入耦合数据节点：板卡 SN 为空");

        foreach (var entry in Channels)
        {
            if (entry.ChannelId == Guid.Empty) continue;
            var valueText = entry.Value.ToString(CultureInfo.InvariantCulture);
            _recordService.WriteCell(station, runId, sn, entry.ChannelId, ColumnId, valueText);
        }

        _logger.Information("批量写入耦合数据节点：批次={RunId} SN={Sn} 字段={ColumnId} 共 {Count} 个通道",
            runId, sn, ColumnId, Channels.Count(c => c.ChannelId != Guid.Empty));

        return new Dictionary<string, object?>();
    }
}
