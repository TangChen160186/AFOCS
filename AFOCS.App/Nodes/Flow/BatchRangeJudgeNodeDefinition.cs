using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.FlowNodeEditor.ViewModels;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Flow;

/// <summary>
/// 批量范围判断节点（数据节点）：对一组 double 输入逐一判断是否处于 [最小值, 最大值] 区间内，
/// 输出布尔结果，不中断流程。输入端口数量随 Values 集合增删而动态变化。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.BatchRangeJudge", "批量范围判断", "运算")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "批量范围判断", "运算")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
public class BatchRangeJudgeNodeDefinition : NodeDefinitionBase, IExecutableNode, IDynamicInputPortNode
{
    private readonly ILogger _logger;
    private ObservableCollection<double> _values = new() { 0, 0 };

    [DisplayName("待判断值")]
    [Description("一组待判断的 double 值；增删集合项会同步增删输入端口")]
    [Category("输入")]
    public ObservableCollection<double> Values
    {
        get => _values;
        set
        {
            if (_values != null) _values.CollectionChanged -= OnValuesChanged;
            _values = value ?? [];
            _values.CollectionChanged += OnValuesChanged;
            DynamicInputsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Result", "结果", NodePortType.Bool, false)]
    [Category("输出")]
    public bool Result
    {
        get;
        set => Set(ref field, value);
    }

    // ========== 配置属性 ==========

    [DisplayName("最小值")]
    [Description("范围判断的下界（含）")]
    [Category("配置")]
    public double MinValue
    {
        get;
        set => Set(ref field, value);
    }

    [DisplayName("最大值")]
    [Description("范围判断的上界（含）")]
    [Category("配置")]
    public double MaxValue
    {
        get;
        set => Set(ref field, value);
    }

    [ImportingConstructor]
    public BatchRangeJudgeNodeDefinition(ILogger logger)
    {
        _logger = logger;
        _values.CollectionChanged += OnValuesChanged;
    }

    // ========== IDynamicInputPortNode ==========

    public int DynamicInputCount => Values.Count;

    public event EventHandler? DynamicInputsChanged;

    public INodePortDefinition GetInputPort(int index)
        => new PortDefinition($"Value{index}", $"值{index + 1}", NodePortType.Double);

    public bool TrySetInputValue(string portName, object? value)
    {
        if (!portName.StartsWith("Value", StringComparison.Ordinal)) return false;
        if (!int.TryParse(portName["Value".Length..], out var index)) return false;
        if (index < 0 || index >= Values.Count) return false;

        Values[index] = Convert.ToDouble(value);
        return true;
    }

    private void OnValuesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => DynamicInputsChanged?.Invoke(this, EventArgs.Empty);

    // ========== 执行 ==========

    public Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        bool allInRange = true;
        for (int i = 0; i < Values.Count; i++)
        {
            double v = Values[i];
            if (v < MinValue || v > MaxValue)
            {
                allInRange = false;
                _logger.Information("批量范围判断：值{i + 1}={V} 不在范围 [{Min}, {Max}] 内", i + 1, v, MinValue, MaxValue);
            }
        }

        Result = allInRange;
        _logger.Information("批量范围判断：结果={Result}（{Count} 个值）", allInRange, Values.Count);
        return Task.FromResult(new Dictionary<string, object?> { ["Result"] = allInRange });
    }
}
