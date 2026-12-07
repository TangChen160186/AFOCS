using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Motion;

/// <summary>
/// 获取多轴位置节点：一次执行同时读取多个轴的当前位置，每个轴对应一个动态输出端口。
/// 工位由入口节点传入（context["WorkPos"]），总线轴通过 GetPositionAsync 读取，
/// 雅克贝斯轴通过 PositionX/Y/Z 读取（单位：脉冲）。
/// 「轴列表」增删集合项即增删输出端口，端口显示名随所选轴变化。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.GetMultiAxisPosition", "获取多轴位置", "运动")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "获取多轴位置", "运动")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1)]
public class GetMultiAxisPositionNodeDefinition : NodeDefinitionBase, IExecutableNode, IDynamicOutputPortNode
{
    private readonly IBusAxisDevice _busAxisDevice;
    private readonly IEnumerable<IAkribisMotion> _akribisMotions;
    private readonly ILogger _logger;

    private ObservableCollection<MultiAxisReadItem> _axes = [new()];

    /// <summary>最近一次执行产生的动态输出端口值（按端口名存储，用于跨执行读取）</summary>
    private Dictionary<string, object?> _lastOutputs = new();

    [ImportingConstructor]
    public GetMultiAxisPositionNodeDefinition(
        IBusAxisDevice busAxisDevice,
        [ImportMany] IEnumerable<IAkribisMotion> akribisMotions,
        ILogger logger)
    {
        _busAxisDevice = busAxisDevice;
        _akribisMotions = akribisMotions;
        _logger = logger;
        AttachCollection(_axes);
    }

    // ========== 配置属性 ==========

    [DisplayName("轴列表")]
    [Description("要同时读取位置的轴；增删集合项会同步增删输出端口，端口显示名随所选轴变化")]
    [Category("配置")]
    public ObservableCollection<MultiAxisReadItem> Axes
    {
        get => _axes;
        set
        {
            if (ReferenceEquals(_axes, value)) return;

            if (_axes != null)
                _axes.CollectionChanged -= OnAxesChanged;
            _axes = value ?? [];
            AttachCollection(_axes);
            DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ========== IDynamicOutputPortNode ==========

    public int DynamicOutputCount => Axes.Count;

    public event EventHandler? DynamicOutputsChanged;

    public INodePortDefinition GetOutputPort(int index)
    {
        var axis = Axes[index].Axis;
        // 端口名按索引稳定命名（Axis0/Axis1/...），显示名用所选轴的中文描述
        return new PortDefinition($"Axis{index}", axis.GetDescription(), NodePortType.Double);
    }

    public bool TryGetOutputValue(string portName, out object? value)
        => _lastOutputs.TryGetValue(portName, out value);

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        if (Axes.Count == 0)
            throw new InvalidOperationException("获取多轴位置节点：未配置任何轴，请先在「轴列表」中添加要读取的轴");

        var akribisInstances = _akribisMotions.ToDictionary(m => m.GetType().Name);

        var outputs = new Dictionary<string, object?>();
        for (int i = 0; i < Axes.Count; i++)
        {
            var axis = Axes[i].Axis;
            double position;
            if (axis.IsBusAxis())
            {
                var busId = axis.ToBusAxisId(station);
                var posResult = await _busAxisDevice.GetPositionAsync(busId);
                if (!posResult.IsSuccess)
                    throw new InvalidOperationException($"{axis.GetDescription()}: 读取位置失败: {posResult.Message}");
                position = posResult.Data;
            }
            else if (axis.IsAkribisAxis())
            {
                var (instanceName, akAxis) = axis.ToAkribis(station);
                if (!akribisInstances.TryGetValue(instanceName, out var motion))
                    throw new InvalidOperationException($"{axis.GetDescription()}: 未找到控制器 {instanceName}");
                position = GetPosition(motion, akAxis);
            }
            else
            {
                throw new InvalidOperationException($"{axis.GetDescription()}: 未知轴类型");
            }

            outputs[$"Axis{i}"] = position;
            _logger.Information("获取多轴位置节点：{Axis} = {Position}", axis.GetDescription(), position);
        }

        _lastOutputs = outputs;
        return outputs;
    }

    // ========== 集合与条目订阅 ==========

    /// <summary>订阅集合变更与所有条目的属性变更（条目轴变化时刷新端口显示名）</summary>
    private void AttachCollection(ObservableCollection<MultiAxisReadItem> collection)
    {
        collection.CollectionChanged += OnAxesChanged;
        foreach (var item in collection)
            item.PropertyChanged += OnAxisItemPropertyChanged;
    }

    private void OnAxesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (MultiAxisReadItem item in e.OldItems)
                item.PropertyChanged -= OnAxisItemPropertyChanged;
        }

        if (e.NewItems != null)
        {
            foreach (MultiAxisReadItem item in e.NewItems)
                item.PropertyChanged += OnAxisItemPropertyChanged;
        }

        DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnAxisItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 端口显示名随所选轴变化，任何条目属性变化都刷新一次即可（当前仅 Axis 一个可编辑属性）
        DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static int GetPosition(IAkribisMotion motion, AkribisAxisId axis) => axis switch
    {
        AkribisAxisId.X => motion.PositionX,
        AkribisAxisId.Y => motion.PositionY,
        AkribisAxisId.Z => motion.PositionZ,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };
}

/// <summary>单个轴读取项：在属性面板中以下拉框（中文描述）选择要读取的轴。</summary>
public class MultiAxisReadItem : PropertyChangedBase
{
    [DisplayName("轴")]
    [ItemsSource(typeof(AxisItemsSource))]
    public EAxis Axis
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CouplingLZ;

    public override string ToString() => Axis.GetDescription();
}
