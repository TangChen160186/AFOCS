using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.FlowNodeEditor.Nodes;

/// <summary>
/// 求平均值节点：对一组 double 输入求算术平均值并输出。
/// 输入端口数量随 Values 集合增删而动态变化。
/// </summary>
[NodeDefinition("Builtin.Average", "求平均值", "运算")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "求平均值", "运算")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
[Export(typeof(INodeDefinition))]
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class AverageNodeDefinition : NodeDefinitionBase, IExecutableNode, IDynamicInputPortNode
{
    private ObservableCollection<double> _values = new() { 0, 0 };

    [DisplayName("待求平均的值")]
    [Description("一组求平均的 double 值；增删集合项会同步增删输入端口")]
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

    [Browsable(false)]
    [NodePort("Average", "平均值", NodePortType.Double, false)]
    [Category("输出")]
    public double Average
    {
        get;
        set => Set(ref field, value);
    }

    public AverageNodeDefinition()
    {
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
        Average = Values.Count == 0 ? 0 : Values.Average();
        return Task.FromResult(new Dictionary<string, object?> { ["Average"] = Average });
    }
}
