using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using AFOCS.FlowNodeEditor.Models;
using Caliburn.Micro;

namespace AFOCS.FlowNodeEditor.ViewModels;

public class NodeViewModel : PropertyChangedBase
{
    public Guid InstanceId { get; }
    public INodeDefinition Definition { get; }

    public string Title
    {
        get;
        set => Set(ref field, value);
    }

    public Point Location
    {
        get;
        set
        {
            var oldLocation = field;
            if (Set(ref field, value))
                LocationChanged?.Invoke(this, oldLocation, value);
        }
    }

    /// <summary>
    /// 节点位置变化事件（节点, 旧位置, 新位置）。
    /// 供编辑器在拖动折叠入口时，同步平移其被隐藏的下游内容。
    /// </summary>
    public event Action<NodeViewModel, Point, Point>? LocationChanged;

    public bool IsSelected
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>节点正在执行</summary>
    public bool IsExecuting
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>节点执行完成</summary>
    public bool IsCompleted
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>节点执行出错</summary>
    public bool HasError
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>节点被折叠隐藏（入口折叠时，其下游节点隐藏）</summary>
    public bool IsHidden
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>入口节点处于折叠状态（用于在标题栏显示折叠提示）</summary>
    public bool IsCollapsedEntry
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>重置执行状态</summary>
    public void ResetExecutionState()
    {
        IsExecuting = false;
        IsCompleted = false;
        HasError = false;
    }

    public ObservableCollection<ConnectorViewModel> Inputs { get; } = [];
    public ObservableCollection<ConnectorViewModel> Outputs { get; } = [];

    /// <summary>动态输入端口（由 IDynamicInputPortNode 生成），与静态端口分开管理</summary>
    private readonly List<ConnectorViewModel> _dynamicInputs = [];

    /// <summary>动态输出端口（由 IDynamicOutputPortNode 生成），与静态端口分开管理</summary>
    private readonly List<ConnectorViewModel> _dynamicOutputs = [];

    /// <summary>动态输入端口被移除时触发，供编辑器断开相关连接</summary>
    public event Action<ConnectorViewModel>? ConnectorRemoved;

    public IEnumerable<ConnectorViewModel> ExecutionInputs => 
        Inputs.Where(c => c.PortType == NodePortType.Execution);
    public IEnumerable<ConnectorViewModel> DataInputs => 
        Inputs.Where(c => c.PortType != NodePortType.Execution);
    public IEnumerable<ConnectorViewModel> ExecutionOutputs => 
        Outputs.Where(c => c.PortType == NodePortType.Execution);
    public IEnumerable<ConnectorViewModel> DataOutputs => 
        Outputs.Where(c => c.PortType != NodePortType.Execution);

    // 说明：Description / IsEnabled 通过 NodeDefinitionHelper 的反射缓存读取，
    // 避免每次绑定求值都做一次 GetProperty 查找（节点多时是明显的开销）。
    public string Description =>
        NodeDefinitionHelper.GetPropertyValue(Definition, "Description") as string ?? string.Empty;

    public bool IsEnabled =>
        NodeDefinitionHelper.GetPropertyValue(Definition, "Enabled") as bool? ?? true;

    public NodeViewModel(INodeDefinition definition, Guid? instanceId = null)
    {
        Definition = definition;
        InstanceId = instanceId ?? Guid.NewGuid();
        Title = NodeDefinitionHelper.GetDisplayName(definition);

        foreach (var port in NodeDefinitionHelper.GetInputPorts(definition))
            Inputs.Add(new ConnectorViewModel(this, port, true));

        foreach (var port in NodeDefinitionHelper.GetOutputPorts(definition))
            Outputs.Add(new ConnectorViewModel(this, port, false));

        // 动态输入端口：数量变化时增量增删，保留已有端口与连接
        if (definition is IDynamicInputPortNode dyn)
            dyn.DynamicInputsChanged += (_, _) => RefreshDynamicInputs();
        RefreshDynamicInputs();

        // 动态输出端口：数量变化时增量增删，保留已有端口与连接
        if (definition is IDynamicOutputPortNode dynOut)
            dynOut.DynamicOutputsChanged += (_, _) => RefreshDynamicOutputs();
        RefreshDynamicOutputs();

        // 端口集合变化时刷新过滤视图（DataInputs / ExecutionInputs 等）
        Inputs.CollectionChanged += (_, _) =>
        {
            NotifyOfPropertyChange(nameof(DataInputs));
            NotifyOfPropertyChange(nameof(ExecutionInputs));
        };
        Outputs.CollectionChanged += (_, _) =>
        {
            NotifyOfPropertyChange(nameof(DataOutputs));
            NotifyOfPropertyChange(nameof(ExecutionOutputs));
        };

        if (definition is INotifyPropertyChanged notifyDef)
        {
            notifyDef.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == "Description")
                {
                    NotifyOfPropertyChange(nameof(Description));
                }
                else if (e.PropertyName == "Enabled")
                {
                    NotifyOfPropertyChange(nameof(IsEnabled));
                }
            };
        }
    }

    /// <summary>增量同步动态输入端口：从末尾增删，避免重建导致已有连线失效</summary>
    private void RefreshDynamicInputs()
    {
        if (Definition is not IDynamicInputPortNode dyn) return;

        int target = dyn.DynamicInputCount;

        // 数量减少：从末尾移除多余端口
        while (_dynamicInputs.Count > target)
        {
            var last = _dynamicInputs[^1];
            Inputs.Remove(last);
            _dynamicInputs.Remove(last);
            ConnectorRemoved?.Invoke(last);
        }

        // 数量增加：在执行输入端口之前追加新端口
        while (_dynamicInputs.Count < target)
        {
            var port = dyn.GetInputPort(_dynamicInputs.Count);
            var conn = new ConnectorViewModel(this, port, true);

            var execInput = Inputs.FirstOrDefault(i => i.PortType == NodePortType.Execution);
            int insertIndex = execInput != null ? Inputs.IndexOf(execInput) : Inputs.Count;
            Inputs.Insert(insertIndex, conn);
            _dynamicInputs.Add(conn);
        }
    }

    /// <summary>增量同步动态输出端口：从末尾增删，避免重建导致已有连线失效</summary>
    private void RefreshDynamicOutputs()
    {
        if (Definition is not IDynamicOutputPortNode dyn) return;

        int target = dyn.DynamicOutputCount;

        // 数量减少：从末尾移除多余端口
        while (_dynamicOutputs.Count > target)
        {
            var last = _dynamicOutputs[^1];
            Outputs.Remove(last);
            _dynamicOutputs.Remove(last);
            ConnectorRemoved?.Invoke(last);
        }

        // 数量增加：在执行输出端口之前追加新端口
        while (_dynamicOutputs.Count < target)
        {
            var port = dyn.GetOutputPort(_dynamicOutputs.Count);
            var conn = new ConnectorViewModel(this, port, false);

            var execOutput = Outputs.FirstOrDefault(o => o.PortType == NodePortType.Execution);
            int insertIndex = execOutput != null ? Outputs.IndexOf(execOutput) : Outputs.Count;
            Outputs.Insert(insertIndex, conn);
            _dynamicOutputs.Add(conn);
        }

        // 端口名按索引稳定命名（不随配置变化），但显示名可能随通道号配置变化，需同步刷新
        for (int i = 0; i < _dynamicOutputs.Count; i++)
        {
            var port = dyn.GetOutputPort(i);
            _dynamicOutputs[i].DisplayName = port.DisplayName;
        }
    }
}