using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.OpticalPowerMeter;

/// <summary>
/// 读功率计节点：按工位选择功率计实例，读取一组槽位/通道的功率（dBm）。
/// 每个读取项对应一个动态输出端口，增删集合项即增删输出端口；始终实时读取。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.OpticalPowerMeter", "读功率计", "设备")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "读功率计", "设备")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1)]
public class OpticalPowerMeterNodeDefinition : NodeDefinitionBase, IExecutableNode, IDynamicOutputPortNode
{
    private readonly ILogger _logger;
    private readonly IEnumerable<IOpticalPowerMeter> _meters;
    private ObservableCollection<PowerReadItem> _channels = [new(), new()];

    /// <summary>最近一次执行产生的动态输出端口值（用于跨执行读取，如“只执行当前节点”后下游取值）</summary>
    private Dictionary<string, object?> _lastOutputs = new();

    [ImportingConstructor]
    public OpticalPowerMeterNodeDefinition(
        ILogger logger,
        [ImportMany] IEnumerable<IOpticalPowerMeter> meters)
    {
        _logger = logger;
        _meters = meters;
        _channels.CollectionChanged += OnChannelsChanged;
    }

    // ========== 配置属性 ==========

    [DisplayName("读取通道")]
    [Description("要读取的功率计通道；增删集合项会同步增删输出端口")]
    [Category("配置")]
    public ObservableCollection<PowerReadItem> Channels
    {
        get => _channels;
        set
        {
            if (_channels != null)
                _channels.CollectionChanged -= OnChannelsChanged;
            _channels = value ?? [];
            _channels.CollectionChanged += OnChannelsChanged;
            DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ========== IDynamicOutputPortNode ==========

    public int DynamicOutputCount => Channels.Count;

    public event EventHandler? DynamicOutputsChanged;

    public INodePortDefinition GetOutputPort(int index)
        => new PortDefinition($"Power{index}", $"功率{index + 1}", NodePortType.Double);

    public bool TryGetOutputValue(string portName, out object? value)
        => _lastOutputs.TryGetValue(portName, out value);

    private void OnChannelsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var meter = _meters.FirstOrDefault(m => m.WorkPos == station);
        if (meter == null)
            throw new InvalidOperationException($"未找到工位 {station} 的功率计实例");

        // 执行期间停掉后台轮询，避免轮询与本节点并发读写同一 TCP 连接导致偶发卡住；读完再恢复
        bool wasMonitoring = meter.IsMonitoring;
        if (wasMonitoring)
            meter.StopMonitoring();

        try
        {
            var outputs = new Dictionary<string, object?>();
            for (int i = 0; i < Channels.Count; i++)
            {
                var item = Channels[i];

                var result = await meter.GetOpmPowerAsync(item.Slot, item.Channel);
                if (!result.IsSuccess)
                    throw new InvalidOperationException($"读取功率计失败(槽位{item.Slot} 通道{item.Channel}): {result.Message}");
                double power = result.Data;

                outputs[$"Power{i}"] = power;
                _logger.Information("读功率计[{Index}]: 槽位 {Slot} 通道 {Channel} = {Power:F3} dBm",
                    i, item.Slot, item.Channel, power);
            }

            _lastOutputs = outputs;
            return outputs;
        }
        finally
        {
            // 恢复后台轮询（若执行前处于轮询状态）
            if (wasMonitoring)
                await meter.StartMonitoring();
        }
    }
}

/// <summary>单个功率计读取项：槽位 + 通道</summary>
public class PowerReadItem : PropertyChangedBase
{
    [DisplayName("槽位")]
    [ItemsSource(typeof(SlotItemsSource))]
    public int Slot
    {
        get;
        set => Set(ref field, value);
    } = 1;

    [DisplayName("通道")]
    [ItemsSource(typeof(ChannelItemsSource))]
    public int Channel
    {
        get;
        set => Set(ref field, value);
    } = 1;

    public override string ToString() => $"槽位{Slot} 通道{Channel}";
}

public class SlotItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();

        // 槽位随工位插损（跳线偏移）配置变化，只列出当前工位配置的槽位
        foreach (var slot in GetSlotsForStation())
            items.Add(slot.SlotNumber, $"槽位 {slot.SlotNumber}");

        return items;
    }

    /// <summary>
    /// 读取当前工位的跳线偏移配置，取其槽位列表；
    /// 配置缺失或读取失败时回退为默认槽位（1-6），避免下拉为空而无法选择。
    /// </summary>
    private static IReadOnlyList<JumperOffsetSlotConfig> GetSlotsForStation()
    {
        try
        {
            var configType = NodeEditContext.Station == WorkPos.Right
                ? typeof(JumperOffsetConfigRight)
                : typeof(JumperOffsetConfigLeft);

            var configService = IoC.Get<IConfigService>();
            var loaded = Task.Run(() => configService.LoadAsync(configType)).GetAwaiter().GetResult();

            if (loaded is JumperOffsetConfig config && config.Slots is { Count: > 0 } slots)
                return slots;
        }
        catch
        {
        }

        return new JumperOffsetConfig().Slots;
    }
}

public class ChannelItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        for (int i = 1; i <= 4; i++)
            items.Add(i, $"通道 {i}");
        return items;
    }
}


