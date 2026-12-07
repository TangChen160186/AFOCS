using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Framework.Framework;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Serilog;

namespace AFOCS.FlowNodeEditor.ViewModels;

/// <summary>
/// 节点编辑器 Document ViewModel —— 流程编辑器的主 ViewModel
/// </summary>

[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class NodeEditorDocumentViewModel : PersistedDocument, IPropertiesSource
{
    private readonly INodeRegistry _nodeRegistry;
    private readonly ILogger _logger;
    private readonly IAxisStopService _axisStopService;

    // ========== 节点编辑器（中间） ==========
    public ObservableCollection<NodeViewModel> Nodes { get; } = [];
    public ObservableCollection<ConnectionViewModel> Connections { get; } = [];

    // ========== 属性面板（右侧） ==========
    public NodeViewModel? SelectedNode => SelectedNodes.FirstOrDefault();

    // ========== IPropertiesSource 实现 ==========
    public object? SelectedObject => SelectedNode?.Definition;

    /// <summary>
    /// 属性面板的编辑上下文：流程当前工位。
    /// 属性面板会把它写入 <see cref="EditContextStore"/>，供按工位过滤的下拉数据源读取
    /// （见 <see cref="NodeEditContext"/>）。
    /// </summary>
    public object EditContext => GlobalWorkPos;

    public event EventHandler? SelectedObjectChanged;

    public ObservableCollection<NodeViewModel> SelectedNodes
    {
        get;
        set
        {
            if (Set(ref field, value))
                NotifyOfPropertyChange(nameof(SelectedNode));
        }
    } = [];



    public void SelectNode(NodeViewModel node)
    {
        if (!SelectedNodes.Contains(node))
        {
            SelectedNodes.Add(node);
            node.IsSelected = true;
            NotifyOfPropertyChange(nameof(SelectedNode));
            SelectedObjectChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void DeselectNode(NodeViewModel node)
    {
        if (SelectedNodes.Remove(node))
        {
            node.IsSelected = false;
            NotifyOfPropertyChange(nameof(SelectedNode));
            SelectedObjectChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ClearSelection()
    {
        foreach (var node in SelectedNodes.ToList())
            node.IsSelected = false;
        SelectedNodes.Clear();
        NotifyOfPropertyChange(nameof(SelectedNode));
        SelectedObjectChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleSelectNode(NodeViewModel node)
    {
        if (SelectedNodes.Contains(node))
            DeselectNode(node);
        else
            SelectNode(node);
    }

    // ========== 缩放和平移 ==========
    public double ViewportZoom
    {
        get;
        set => Set(ref field, value);
    } = 1.0f;

    
    public Point ViewportLocation
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>由 View 注入的「适应画布」回调（依赖编辑器实例）</summary>
    public System.Action? RequestFitToScreen { get; set; }

    /// <summary>由 View 注入的「节点居中」回调：把指定节点移到视野中心（依赖编辑器实例）</summary>
    public System.Action<NodeViewModel>? RequestBringNodeIntoView { get; set; }

    public string ExecutionStatus
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>当前执行是否出错（状态栏红色提示）</summary>
    public bool HasExecutionError
    {
        get;
        set => Set(ref field, value);
    }

    /// <summary>设置状态栏文字并同步错误标志</summary>
    protected void SetExecutionStatus(string message, bool isError = false)
    {
        ExecutionStatus = message;
        HasExecutionError = isError;
    }

    // ========== 全局工位选择 ==========

    /// <summary>
    /// 全局工位选择：执行 / 单步时注入执行器上下文的工位。
    /// 该值随流程文件一起保存，每个流程文件记住自己的工位；修改后文档标记为已修改。
    /// </summary>
    public WorkPos GlobalWorkPos
    {
        get;
        set
        {
            if (!Set(ref field, value))
                return;

            IsDirty = true;

            // 工位变化会改变工位相关的下拉候选（IO 信号 / 相机 / 示教点 / 压力传感器 / 功率计槽位），
            // 触发属性面板重建属性项，使下拉按新工位重新求值。
            SelectedObjectChanged?.Invoke(this, EventArgs.Empty);
        }
    } = WorkPos.Left;

    /// <summary>工位选项列表（供 ComboBox 绑定）</summary>
    public IReadOnlyList<WorkPosItem> WorkPosOptions { get; } =
    [
        new WorkPosItem(WorkPos.Left, "左工位"),
        new WorkPosItem(WorkPos.Right, "右工位"),
    ];

    /// <summary>工位下拉项</summary>
    public record WorkPosItem(WorkPos Value, string DisplayName);

    // ========== 命令 ==========
    public ICommand DeleteSelectedNodeCommand { get; }
    public ICommand DeleteSelectedConnectionCommand { get; }
    public ICommand ClearAllCommand { get; }
    public ICommand ConnectionCompletedCommand { get; }
    public ICommand DisconnectConnectorCommand { get; }
    public ICommand RemoveConnectionCommand { get; }
    public ICommand ExecuteCommand { get; }
    public ICommand ExecuteFromSelectedNodeCommand { get; }
    public ICommand ExecuteSingleNodeCommand { get; }
    public ICommand StepForwardCommand { get; }
    public ICommand CopyNodesCommand { get; }
    public ICommand PasteNodesCommand { get; }
    public ICommand FitToScreenCommand { get; }
    public ICommand CancelCommand { get; }

    // ========== 复制粘贴缓存 ==========

    private sealed record CopiedNode(Guid InstanceId, string TypeId, string Serialized, double X, double Y);

    private sealed record CopiedConnection(Guid SourceInstanceId, string SourcePortName,
        Guid TargetInstanceId, string TargetPortName);

    private sealed record CopyPasteData(List<CopiedNode> Nodes, List<CopiedConnection> Connections);

    private CopyPasteData? _clipboard;
    private double _pasteOffsetX, _pasteOffsetY;

    // ========== 入口折叠（双击入口隐藏其下游整段流程，再双击展开） ==========

    /// <summary>处于折叠状态的入口节点 InstanceId 集合（纯视图状态，不随文件保存）</summary>
    private readonly HashSet<Guid> _collapsedEntries = [];

    /// <summary>
    /// 每个折叠入口对应的应隐藏节点集合（随 <see cref="RefreshFoldVisibility"/> 重算并缓存），
    /// 拖动折叠入口时据此同步平移隐藏内容。
    /// </summary>
    private readonly Dictionary<Guid, HashSet<Guid>> _foldSets = [];

    /// <summary>上一次折叠重算是否真的隐藏了内容（用于 <see cref="RefreshFoldVisibility"/> 快速返回）</summary>
    private bool _anyHidden;

    /// <summary>
    /// 批量构建期间（打开大文件 / 一次粘贴大量节点）挂起折叠重算与脏标记，
    /// 避免「每加一条连线就全量重算一次折叠可见性」造成的 O(节点数 × 连线数) 退化。
    /// </summary>
    private bool _bulkUpdating;

    // ========== 加载状态（供视图显示加载遮罩 / 进度） ==========

    /// <summary>每处理这么多项（节点 / 连线）就让出一次 UI 线程，保持界面可响应</summary>
    private const int LoadChunkSize = 40;

    /// <summary>是否正在加载流程文件</summary>
    public bool IsLoading
    {
        get;
        private set => Set(ref field, value);
    }

    /// <summary>加载进度文本（如「正在加载流程… 120/860」）</summary>
    public string LoadingStatus
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>
    /// 让出 UI 线程一个回合（低于渲染优先级），使加载进度能刷新、窗口保持可响应。
    /// </summary>
    private static async Task YieldToUiAsync()
    {
        // 非 WPF 宿主（无 Application）时无需让出
        if (Application.Current?.Dispatcher == null) return;

        await Dispatcher.Yield(DispatcherPriority.Background);
    }

    /// <summary>节点是否为入口（有执行输出且无执行输入）</summary>
    private static bool IsEntryNode(NodeViewModel node)
        => node.Outputs.Any(o => o.PortType == NodePortType.Execution) &&
           node.Inputs.All(i => i.PortType != NodePortType.Execution);

    /// <summary>
    /// 切换入口折叠状态：折叠时隐藏该入口下游整段流程（含给下游节点供数的数据来源节点），
    /// 再次双击展开。仅入口节点有效；返回是否发生了切换。
    /// </summary>
    public bool ToggleEntryCollapse(NodeViewModel node)
    {
        if (!IsEntryNode(node)) return false;

        if (_collapsedEntries.Contains(node.InstanceId))
            _collapsedEntries.Remove(node.InstanceId);
        else
            _collapsedEntries.Add(node.InstanceId);

        RefreshFoldVisibility();
        return true;
    }

    /// <summary>
    /// 依据当前折叠的入口集合，重新计算并应用节点 / 连线的隐藏状态。
    /// 隐藏规则：入口下游（沿执行边可达）的全部节点 + 为这些节点供数的数据来源节点；
    /// 任一端点被隐藏的连线也一并隐藏。
    /// </summary>
    private void RefreshFoldVisibility()
    {
        // 快速返回：没有折叠入口、上次也没隐藏过任何内容时无需全量重算。
        // 增删节点 / 添加连线都会调用本方法，节点多时全量重算代价很高。
        if (_collapsedEntries.Count == 0 && !_anyHidden) return;

        // 清除已不存在节点的折叠标记
        if (_collapsedEntries.Count > 0)
        {
            var liveIds = new HashSet<Guid>(Nodes.Count);
            foreach (var node in Nodes)
                liveIds.Add(node.InstanceId);

            _collapsedEntries.RemoveWhere(id => !liveIds.Contains(id));
        }

        _foldSets.Clear();

        foreach (var node in Nodes)
        {
            node.IsHidden = false;
            node.IsCollapsedEntry = false;
        }
        foreach (var conn in Connections)
            conn.IsHidden = false;

        if (_collapsedEntries.Count == 0)
        {
            _anyHidden = false;
            return;
        }

        // 建立索引后再遍历：原实现用 Nodes.FirstOrDefault / Connections.Where 在双层循环里做线性查找，
        // 复杂度为 O(节点数 × 连线数)，折叠时节点多会明显卡顿。
        var nodeById = new Dictionary<Guid, NodeViewModel>(Nodes.Count);
        foreach (var node in Nodes)
            nodeById[node.InstanceId] = node;

        var connectionsByOutput = new Dictionary<ConnectorViewModel, List<ConnectionViewModel>>();
        var connectionsByInput = new Dictionary<ConnectorViewModel, List<ConnectionViewModel>>();
        foreach (var conn in Connections)
        {
            if (!connectionsByOutput.TryGetValue(conn.Output, out var outList))
                connectionsByOutput[conn.Output] = outList = [];
            outList.Add(conn);

            if (!connectionsByInput.TryGetValue(conn.Input, out var inList))
                connectionsByInput[conn.Input] = inList = [];
            inList.Add(conn);
        }

        var hidden = new HashSet<Guid>();
        foreach (var entryId in _collapsedEntries)
        {
            if (!nodeById.TryGetValue(entryId, out var entry)) continue;

            entry.IsCollapsedEntry = true;

            // 缓存每个入口对应的折叠集合，供拖动入口时同步平移隐藏内容
            var folded = new HashSet<Guid>();
            CollectFoldedNodes(entry, folded, nodeById, connectionsByOutput, connectionsByInput);
            _foldSets[entryId] = folded;

            hidden.UnionWith(folded);
        }

        foreach (var node in Nodes)
            node.IsHidden = hidden.Contains(node.InstanceId);

        foreach (var conn in Connections)
            conn.IsHidden = hidden.Contains(conn.Output.ParentInstanceId) ||
                            hidden.Contains(conn.Input.ParentInstanceId);

        _anyHidden = hidden.Count > 0;

        // 被折叠隐藏的节点若处于选中状态则取消选中，避免属性面板编辑不可见节点
        foreach (var node in SelectedNodes.Where(n => n.IsHidden).ToList())
            DeselectNode(node);
    }

    /// <summary>收集入口折叠时应隐藏的节点集合：执行下游 + 为这些节点供数的数据来源节点。</summary>
    private static void CollectFoldedNodes(
        NodeViewModel entry,
        HashSet<Guid> hidden,
        IReadOnlyDictionary<Guid, NodeViewModel> nodeById,
        IReadOnlyDictionary<ConnectorViewModel, List<ConnectionViewModel>> connectionsByOutput,
        IReadOnlyDictionary<ConnectorViewModel, List<ConnectionViewModel>> connectionsByInput)
    {
        // 1. 沿执行边向后收集下游节点
        var visited = new HashSet<Guid> { entry.InstanceId };
        var queue = new Queue<NodeViewModel>();
        queue.Enqueue(entry);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            foreach (var output in current.Outputs)
            {
                if (output.PortType != NodePortType.Execution) continue;
                if (!connectionsByOutput.TryGetValue(output, out var outConns)) continue;

                foreach (var conn in outConns)
                {
                    if (!nodeById.TryGetValue(conn.Input.ParentInstanceId, out var next)) continue;
                    if (!visited.Add(next.InstanceId)) continue;

                    if (!IsEntryNode(next))
                        hidden.Add(next.InstanceId);

                    queue.Enqueue(next);
                }
            }
        }

        // 2. 收集为被隐藏节点供数的数据来源节点（沿数据边向前回溯，跳过入口节点）
        var dataSeeds = new Queue<NodeViewModel>();
        foreach (var id in hidden)
        {
            if (nodeById.TryGetValue(id, out var node))
                dataSeeds.Enqueue(node);
        }

        var dataVisited = new HashSet<Guid>();
        while (dataSeeds.Count > 0)
        {
            var current = dataSeeds.Dequeue();
            if (!dataVisited.Add(current.InstanceId)) continue;

            foreach (var input in current.Inputs)
            {
                if (input.PortType == NodePortType.Execution) continue;
                if (!connectionsByInput.TryGetValue(input, out var inConns)) continue;

                foreach (var conn in inConns)
                {
                    if (!nodeById.TryGetValue(conn.Output.ParentInstanceId, out var source)) continue;
                    if (source.InstanceId == entry.InstanceId) continue;
                    if (IsEntryNode(source)) continue;

                    hidden.Add(source.InstanceId);
                    dataSeeds.Enqueue(source);
                }
            }
        }
    }

    // ========== 单步执行状态 ==========

    /// <summary>整流程 / 从选中节点 / 单节点执行时使用的执行器（取消时中止）</summary>
    private FlowExecutor? _activeExecutor;

    /// <summary>单步会话使用的执行器（会话内保留上下文与节点输出）</summary>
    private FlowExecutor? _stepExecutor;

    /// <summary>单步会话起点（用户首次点击单步时选中的节点）</summary>
    private NodeViewModel? _stepStartNode;

    /// <summary>流程中所有入口节点（按优先级升序，会话开始时快照）</summary>
    private readonly List<NodeViewModel> _stepEntryNodes = [];

    /// <summary>本次会话的根节点（起点 + 已按优先级释放的入口），每次重建时推导</summary>
    private readonly List<NodeViewModel> _stepRoots = [];

    /// <summary>已执行节点顺序（重放历史，用于重建触发集合与前沿）</summary>
    private readonly List<NodeViewModel> _stepHistory = [];

    /// <summary>已执行节点集合（O(1) 判定）</summary>
    private readonly HashSet<Guid> _stepExecuted = [];

    /// <summary>已触发（进入单步前沿）的节点，按触发顺序</summary>
    private readonly List<NodeViewModel> _stepTriggered = [];

    /// <summary>已触发且其已触发的执行上游全部执行完毕、可以执行的节点（并行时可能多个）</summary>
    private readonly List<NodeViewModel> _stepReady = [];

    /// <summary>是否有流程 / 单步正在执行：执行期间所有执行类按钮不可点击，避免并发执行</summary>
    public bool IsBusy
    {
        get;
        private set => Set(ref field, value);
    }

    // ========== 执行状态 ==========

    [ImportingConstructor]
    public NodeEditorDocumentViewModel(INodeRegistry nodeRegistry, IAxisStopService axisStopService, ILogger logger)
    {
        _nodeRegistry = nodeRegistry;
        _axisStopService = axisStopService;
        _logger = logger;

        DeleteSelectedNodeCommand = new RelayCommand(_ =>
        {
            if (SelectedNodes.Count == 0) return;
            var selectedIds = SelectedNodes.Select(n => n.InstanceId).ToHashSet();
            var related = Connections.Where(c =>
                selectedIds.Contains(c.Output.ParentInstanceId) ||
                selectedIds.Contains(c.Input.ParentInstanceId)).ToList();
            foreach (var conn in related)
            {
                conn.Output.IsConnected = false;
                conn.Input.IsConnected = false;
                Connections.Remove(conn);
            }
            foreach (var node in SelectedNodes.ToList())
                Nodes.Remove(node);
            ClearSelection();
            RefreshFoldVisibility();
            IsDirty = true;
        });

        DeleteSelectedConnectionCommand = new RelayCommand(_ =>
        {
            if (SelectedConnection == null) return;
            SelectedConnection.Output.IsConnected = false;
            SelectedConnection.Input.IsConnected = false;
            Connections.Remove(SelectedConnection);
            SelectedConnection = null;
            RefreshFoldVisibility();
            IsDirty = true;
        });

        ClearAllCommand = new RelayCommand(_ =>
        {
            foreach (var conn in Connections)
            {
                conn.Output.IsConnected = false;
                conn.Input.IsConnected = false;
            }
            Nodes.Clear();
            _collapsedEntries.Clear();
            _foldSets.Clear();
            _anyHidden = false;
            Connections.Clear();
            ClearSelection();
            IsDirty = true;
        });

        // Nodify 连接完成命令 —— 参数为 (object Source, object? Target) 元组
        ConnectionCompletedCommand = new RelayCommand(param =>
        {
            if (param is not ValueTuple<object, object?> tuple) return;
            var source = tuple.Item1 as ConnectorViewModel;
            var target = tuple.Item2 as ConnectorViewModel;
            if (source == null || target == null) return;
            AddConnection(source, target);
        });

        // Nodify 断开连接器命令 —— 参数为连接器自身
        DisconnectConnectorCommand = new RelayCommand(param =>
        {
            if (param is ConnectorViewModel connector)
            {
                DisconnectConnector(connector);
            }
        });

        // Nodify 移除连接命令 —— 参数为连接的 DataContext
        RemoveConnectionCommand = new RelayCommand(param =>
        {
            if (param is ConnectionViewModel conn)
            {
                conn.Output.IsConnected = false;
                conn.Input.IsConnected = false;
                RefreshFoldVisibility();
                Connections.Remove(conn);
                IsDirty = true;
            }
        });

        // 执行流程图（执行期间 / 加载期间所有执行类按钮禁用）
        ExecuteCommand = new RelayCommand(
            _ => _ = ExecuteFlowAsync(),
            _ => !IsBusy && !IsLoading);

        // 从选中节点开始执行
        ExecuteFromSelectedNodeCommand = new RelayCommand(
            _ => _ = ExecuteFromSelectedNodeAsync(),
            _ => !IsBusy && !IsLoading);

        // 只执行当前选中节点
        ExecuteSingleNodeCommand = new RelayCommand(
            _ => _ = ExecuteSingleNodeAsync(),
            _ => !IsBusy && !IsLoading);

        // 单步：执行当前选中节点，并把选中项前进到执行前沿中的下一个节点
        StepForwardCommand = new RelayCommand(
            _ => _ = StepForwardAsync(),
            _ => !IsBusy && !IsLoading && SelectedNodes.Count > 0);

        // 复制选中节点（含选中节点之间的连接）
        CopyNodesCommand = new RelayCommand(_ => CopyNodes());

        // 粘贴复制的内容（生成新节点实例，自动错位摆放）
        PasteNodesCommand = new RelayCommand(_ => PasteNodes());

        // 缩放适应所有节点（编辑器实例由 View 注入回调）
        FitToScreenCommand = new RelayCommand(_ => RequestFitToScreen?.Invoke());

        // 取消：停止当前工位所有轴并中止正在运行的执行（仅执行期间可用）
        CancelCommand = new RelayCommand(
            _ => _ = CancelExecutionAsync(),
            _ => IsBusy && !IsLoading);
    }

    // ========== 复制粘贴 ==========

    /// <summary>复制选中节点及其内部连接</summary>
    public void CopyNodes()
    {
        if (SelectedNodes.Count == 0) return;

        var selectedIds = SelectedNodes.Select(n => n.InstanceId).ToHashSet();

        var copiedNodes = SelectedNodes
            .Select(n => new CopiedNode(
                n.InstanceId,
                NodeDefinitionHelper.GetTypeId(n.Definition),
                JsonSerializer.Serialize(n.Definition, n.Definition.GetType()),
                n.Location.X,
                n.Location.Y))
            .ToList();

        // 只复制选中节点之间的连接，与外部节点的连接不复制
        var copiedConns = Connections
            .Where(c => selectedIds.Contains(c.Output.ParentInstanceId) &&
                        selectedIds.Contains(c.Input.ParentInstanceId))
            .Select(c => new CopiedConnection(
                c.Output.ParentInstanceId, c.Output.Name,
                c.Input.ParentInstanceId, c.Input.Name))
            .ToList();

        _clipboard = new CopyPasteData(copiedNodes, copiedConns);
        _pasteOffsetX = _pasteOffsetY = 0;
    }

    /// <summary>粘贴复制的节点：创建新实例并恢复内部连接，选中粘贴出的节点</summary>
    public void PasteNodes()
    {
        if (_clipboard == null || _clipboard.Nodes.Count == 0) return;

        // 每次粘贴相对上次错位，避免多次粘贴完全重叠
        _pasteOffsetX += 30;
        _pasteOffsetY += 30;

        ClearSelection();
        var map = new Dictionary<Guid, NodeViewModel>();

        // 批量构建：挂起「逐条连线全量重算折叠可见性」
        _bulkUpdating = true;
        try
        {
            foreach (var copied in _clipboard.Nodes)
            {
                var def = _nodeRegistry.CreateInstance(copied.TypeId);
                if (def == null) continue;

                // 还原属性（与 DoLoad 相同的还原方式）
                NodeDefinitionHelper.ApplySerialized(def, copied.Serialized);

                var vm = new NodeViewModel(def)
                {
                    Location = new Point(copied.X + _pasteOffsetX, copied.Y + _pasteOffsetY)
                };
                RegisterNode(vm);
                Nodes.Add(vm);
                map[copied.InstanceId] = vm;
                SelectNode(vm);
            }

            foreach (var copied in _clipboard.Connections)
            {
                if (!map.TryGetValue(copied.SourceInstanceId, out var src) ||
                    !map.TryGetValue(copied.TargetInstanceId, out var tgt)) continue;

                var srcPort = src.Outputs.FirstOrDefault(p => p.Name == copied.SourcePortName);
                var tgtPort = tgt.Inputs.FirstOrDefault(p => p.Name == copied.TargetPortName);
                if (srcPort == null || tgtPort == null) continue;

                AddConnection(srcPort, tgtPort);
            }
        }
        finally
        {
            _bulkUpdating = false;
        }

        RefreshFoldVisibility();
        IsDirty = true;
    }

    // ========== 选中连接 ==========
    private ConnectionViewModel? _selectedConnection;
    public ConnectionViewModel? SelectedConnection
    {
        get => _selectedConnection;
        set { _selectedConnection = value; NotifyOfPropertyChange(); }
    }

    // ========== 从框架工具箱创建节点 ==========
    public NodeViewModel? CreateNodeFromToolboxType(Type itemType)
    {
        if (itemType == null || !typeof(INodeDefinition).IsAssignableFrom(itemType))
            return null;

        var definition = IoC.GetInstance(itemType, null) as INodeDefinition;
        if (definition == null) return null;

        var vm = new NodeViewModel(definition);
        RegisterNode(vm);
        return vm;
    }

    /// <summary>为新节点挂接端口移除 / 位置变化事件，保证动态端口被删时同步清理连接</summary>
    private void RegisterNode(NodeViewModel vm)
    {
        vm.ConnectorRemoved += OnConnectorRemoved;
        vm.LocationChanged += OnNodeLocationChanged;
    }

    /// <summary>
    /// 折叠入口被拖动时，同步平移其被折叠隐藏的下游内容，保证展开后流程与入口保持相对位置。
    /// 未折叠的节点不联动，避免影响正常的多选拖动。
    /// </summary>
    private void OnNodeLocationChanged(NodeViewModel node, Point oldLocation, Point newLocation)
    {
        if (!_foldSets.TryGetValue(node.InstanceId, out var folded) || folded.Count == 0) return;

        var dx = newLocation.X - oldLocation.X;
        var dy = newLocation.Y - oldLocation.Y;
        if (dx == 0 && dy == 0) return;

        foreach (var other in Nodes)
        {
            if (!folded.Contains(other.InstanceId)) continue;
            other.Location = new Point(other.Location.X + dx, other.Location.Y + dy);
        }
    }

    private void OnConnectorRemoved(ConnectorViewModel connector)
    {
        var related = Connections.Where(c =>
            c.Output == connector || c.Input == connector).ToList();
        foreach (var conn in related)
        {
            conn.Output.IsConnected = false;
            conn.Input.IsConnected = false;
            Connections.Remove(conn);
        }
        if (related.Count > 0)
        {
            RefreshFoldVisibility();
            IsDirty = true;
        }
    }

    // ========== 连接操作 ==========
    public bool CanConnect(ConnectorViewModel source, ConnectorViewModel target)
    {
        // 必须一输一出
        if (source.IsInput == target.IsInput) return false;
        // 不能自连
        if (source.ParentInstanceId == target.ParentInstanceId) return false;

        // 端口类型校验
        var output = source.IsInput ? target : source;
        var input = source.IsInput ? source : target;

        if (!IsPortTypeCompatible(output.PortType, input.PortType))
            return false;

        // 输入端口只能有一个连接，但允许重新连接（会先断开旧连接）
        // 输出端口可以连接多个输入
        return true;
    }

    /// <summary>检查输出端口类型是否兼容输入端口类型</summary>
    private static bool IsPortTypeCompatible(NodePortType output, NodePortType input)
    {
        // Execution 只能连 Execution
        if (output == NodePortType.Execution || input == NodePortType.Execution)
            return output == NodePortType.Execution && input == NodePortType.Execution;

        // Any 输入接受任何类型，Any 输出可以连任何输入
        if (input == NodePortType.Any || output == NodePortType.Any)
            return true;

        // 同类型兼容
        if (output == input) return true;

        // Int 可连 Double（自动扩展）
        if (output == NodePortType.Int && input == NodePortType.Double) return true;

        return false;
    }

    public void AddConnection(ConnectorViewModel source, ConnectorViewModel target)
    {
        if (!CanConnect(source, target)) return;

        if (source.IsInput) (source, target) = (target, source);

        // 数据输入端口只允许一条连接，已有连接时先断开旧连接；
        // 执行输入端口允许多条连接（多个上游并行分支汇聚到同一节点）
        if (target.PortType != NodePortType.Execution)
        {
            var existingConn = Connections.FirstOrDefault(c => c.Input == target);
            if (existingConn != null)
            {
                existingConn.Output.IsConnected = false;
                existingConn.Input.IsConnected = false;
                Connections.Remove(existingConn);
            }
        }

        var conn = new ConnectionViewModel(source, target);
        Connections.Add(conn);

        // 批量构建期间（打开文件 / 大量粘贴）不做全量折叠重算与脏标记，由调用方统一收尾
        if (_bulkUpdating) return;

        RefreshFoldVisibility();
        IsDirty = true;
    }

    public void DisconnectConnector(ConnectorViewModel connector)
    {
        var related = Connections.Where(c =>
            c.Output == connector || c.Input == connector).ToList();
        foreach (var conn in related)
        {
            conn.Output.IsConnected = false;
            conn.Input.IsConnected = false;
            Connections.Remove(conn);
        }

        if (_bulkUpdating) return;

        // 旧实现的刷新调用被误放在 foreach 内部，断多条连线时会重复全量重算
        RefreshFoldVisibility();
        IsDirty = true;
    }

    // ========== 持久化 ==========
    protected override Task DoNew()
    {
        CloseStepSession();
        Nodes.Clear();
        Connections.Clear();
        _collapsedEntries.Clear();
        _foldSets.Clear();
        _anyHidden = false;
        ClearSelection();
        GlobalWorkPos = WorkPos.Left;
        return Task.CompletedTask;
    }

    protected override async Task DoLoad(string filePath)
    {
        _collapsedEntries.Clear();
        _foldSets.Clear();
        _anyHidden = false;
        CloseStepSession();

        var json = await File.ReadAllTextAsync(filePath);
        var graph = JsonSerializer.Deserialize<FlowGraph>(json);
        if (graph == null) return;

        // 还原该流程文件记忆的工位（旧文件无此字段或为 0 时，回退到左工位）
        GlobalWorkPos = graph.WorkPos == 0 ? WorkPos.Left : graph.WorkPos;

        // 批量构建：
        // 1. 挂起折叠重算与脏标记（否则每加一条连线都要全量重算一次）；
        // 2. 每构建一批节点/连线就让出一次 UI 线程，避免窗口长时间无响应（大文件可能上万项）。
        _bulkUpdating = true;
        IsLoading = true;
        try
        {
            Nodes.Clear();
            Connections.Clear();

            int total = graph.Nodes.Count + graph.Connections.Count;
            int done = 0;
            int chunk = 0;
            LoadingStatus = $"正在加载流程… 0/{total}";

            var nodeMap = new Dictionary<Guid, NodeViewModel>(graph.Nodes.Count);
            foreach (var nd in graph.Nodes)
            {
                var def = _nodeRegistry.CreateInstance(nd.TypeId);
                if (def == null) continue;
                var vm = new NodeViewModel(def, nd.InstanceId)
                {
                    Location = new System.Windows.Point(nd.X, nd.Y)
                };

                // 按属性声明类型还原（类型转换由 System.Text.Json 处理）
                NodeDefinitionHelper.ApplySerialized(def, nd.Serialized);

                RegisterNode(vm);
                Nodes.Add(vm);
                nodeMap[nd.InstanceId] = vm;

                done++;
                if (++chunk >= LoadChunkSize)
                {
                    chunk = 0;
                    LoadingStatus = $"正在加载流程… {done}/{total}";
                    await YieldToUiAsync();
                }
            }

            foreach (var cd in graph.Connections)
            {
                if (!nodeMap.TryGetValue(cd.SourceNodeId, out var srcVm)) continue;
                if (!nodeMap.TryGetValue(cd.TargetNodeId, out var tgtVm)) continue;
                var srcPort = srcVm.Outputs.FirstOrDefault(p => p.Name == cd.SourcePortName);
                var tgtPort = tgtVm.Inputs.FirstOrDefault(p => p.Name == cd.TargetPortName);
                if (srcPort == null || tgtPort == null) continue;
                if (CanConnect(srcPort, tgtPort))
                    AddConnection(srcPort, tgtPort);

                done++;
                if (++chunk >= LoadChunkSize)
                {
                    chunk = 0;
                    LoadingStatus = $"正在加载流程… {done}/{total}";
                    await YieldToUiAsync();
                }
            }
        }
        finally
        {
            _bulkUpdating = false;
            IsLoading = false;
            LoadingStatus = string.Empty;
            CommandManager.InvalidateRequerySuggested();
        }

        // 加载过程中的赋值（工位、添加连接）不算用户修改
        IsDirty = false;
    }

    protected override async Task DoSave(string filePath)
    {
        var graph = new FlowGraph
        {
            // 每个流程文件记住自己的工位
            WorkPos = GlobalWorkPos == 0 ? WorkPos.Left : GlobalWorkPos,
        };

        foreach (var node in Nodes)
        {
            graph.Nodes.Add(new FlowNodeData
            {
                InstanceId = node.InstanceId,
                TypeId = NodeDefinitionHelper.GetTypeId(node.Definition),
                X = node.Location.X,
                Y = node.Location.Y,
                Serialized = JsonSerializer.Serialize(node.Definition, node.Definition.GetType())
            });
        }

        foreach (var conn in Connections)
        {
            graph.Connections.Add(new FlowConnectionData
            {
                SourceNodeId = conn.Output.ParentInstanceId,
                SourcePortName = conn.Output.Name,
                TargetNodeId = conn.Input.ParentInstanceId,
                TargetPortName = conn.Input.Name
            });
        }

        var json = JsonSerializer.Serialize(graph, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(filePath, json);
    }

    // ========== 流程执行 ==========
    public virtual async Task ExecuteFlowAsync()
    {
        if (Nodes.Count == 0)
        {
            SetExecutionStatus("没有可执行的节点");
            return;
        }

        CloseStepSession();
        foreach (var n in Nodes)
            n.ResetExecutionState();

        IsBusy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            SetExecutionStatus("正在执行...");

            var executor = IoC.Get<FlowExecutor>();
            _activeExecutor = executor;

            executor.NodeStateChanged += async (id, state) =>
            {
                if (state == NodeExecutionState.Executing)
                    await Task.Delay(300);
            };

            var results = await executor.ExecuteAsync(Nodes.ToList(), Connections.ToList(), GlobalWorkPos);
            SetExecutionStatus(executor.WasCancelled ? "执行已取消" : $"执行完成，共 {results.Count} 个节点",
                isError: executor.WasCancelled);
        }
        catch (Exception ex)
        {
            SetExecutionStatus($"执行失败: {GetExecutionError(ex)}", isError: true);
        }
        finally
        {
            _activeExecutor = null;
            IsBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public virtual async Task ExecuteFromSelectedNodeAsync()
    {
        if (SelectedNode == null)
        {
            SetExecutionStatus("请先选中一个节点");
            return;
        }

        CloseStepSession();
        foreach (var n in Nodes)
            n.ResetExecutionState();

        IsBusy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            SetExecutionStatus($"从节点 '{SelectedNode.Title}' 开始执行...");

            var executor = IoC.Get<FlowExecutor>();
            _activeExecutor = executor;

            executor.NodeStateChanged += async (id, state) =>
            {
                if (state == NodeExecutionState.Executing)
                    await Task.Delay(300);
            };

            // 设置全局工位后再从选中节点执行
            executor.SetWorkPos(GlobalWorkPos);
            var results = await executor.ExecuteFromNodeAsync(SelectedNode, Nodes.ToList(), Connections.ToList());
            SetExecutionStatus(executor.WasCancelled ? "执行已取消" : $"执行完成，共 {results.Count} 个节点",
                isError: executor.WasCancelled);
        }
        catch (Exception ex)
        {
            SetExecutionStatus($"执行失败: {GetExecutionError(ex)}", isError: true);
        }
        finally
        {
            _activeExecutor = null;
            IsBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public virtual async Task ExecuteSingleNodeAsync()
    {
        if (SelectedNode == null)
        {
            SetExecutionStatus("请先选中一个节点");
            return;
        }

        CloseStepSession();
        foreach (var n in Nodes)
            n.ResetExecutionState();

        IsBusy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            SetExecutionStatus($"执行节点 '{SelectedNode.Title}'...");

            var executor = IoC.Get<FlowExecutor>();
            _activeExecutor = executor;

            executor.NodeStateChanged += async (id, state) =>
            {
                if (state == NodeExecutionState.Executing)
                    await Task.Delay(300);
            };

            // 设置全局工位
            executor.SetWorkPos(GlobalWorkPos);
            var results = await executor.ExecuteSingleNodeAsync(SelectedNode, Nodes.ToList(), Connections.ToList());
            SetExecutionStatus(executor.WasCancelled ? "执行已取消" : results.Count > 0 ? "执行完成" : "节点未执行",
                isError: executor.WasCancelled);
        }
        catch (Exception ex)
        {
            SetExecutionStatus($"执行失败: {GetExecutionError(ex)}", isError: true);
        }
        finally
        {
            _activeExecutor = null;
            IsBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    // ========== 取消执行 ==========

    /// <summary>
    /// 取消当前正在执行的流程 / 单步：先中止正在运行的执行器（立即取消令牌，让等待中的节点尽快退出），
    /// 再停止当前工位的所有轴（普通停止，非急停），使流程停在当前步骤。
    /// </summary>
    public async Task CancelExecutionAsync()
    {
        // 1. 先中止正在运行的执行器（整流程 / 从选中节点 / 单节点 / 单步），令牌立即生效
        _activeExecutor?.Cancel();
        _stepExecutor?.Cancel();

        // 2. 停止当前工位所有轴（EtherCAT 总线轴 + 雅克贝斯直连轴）
        try
        {
            await _axisStopService.StopAllAxesAsync(GlobalWorkPos, emergency: false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "取消执行时停止当前工位所有轴失败");
        }

        SetExecutionStatus("执行已取消", isError: true);
    }

    // ========== 单步执行 ==========

    /// <summary>
    /// 向下单步：执行当前选中的第一个节点，然后刷新待执行前沿并选中前沿中的下一个节点。
    /// 并行扇出时前沿会有多个节点（依次单步），汇聚节点等到其已触发的上游全部执行完毕才进入前沿。
    /// 若所选节点不在当前前沿中，则以该节点为起点开启新的单步会话。
    /// </summary>
    public virtual async Task StepForwardAsync()
    {
        if (IsBusy) return;

        if (Nodes.Count == 0)
        {
            SetExecutionStatus("没有可执行的节点");
            return;
        }

        var target = SelectedNodes.FirstOrDefault();
        if (target == null)
        {
            SetExecutionStatus("请先选中要单步执行的节点");
            return;
        }

        IsBusy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            // 所选节点不在当前待执行前沿 → 以该节点为起点重新开始单步会话
            var restarted = _stepExecutor == null || !_stepReady.Contains(target);
            if (restarted)
                StartStepSession(target);

            await ExecuteStepAsync(target, restarted);
        }
        finally
        {
            IsBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>以指定节点为起点开启单步会话（纳入流程入口，供按优先级跳转到下一个入口）</summary>
    private void StartStepSession(NodeViewModel start)
    {
        CloseStepSession();

        _stepExecutor = IoC.Get<FlowExecutor>();
        _stepExecutor.BeginStepSession(GlobalWorkPos);

        _stepStartNode = start;

        var nodes = Nodes.ToList();
        var conns = Connections.ToList();
        var entries = FlowExecutor.GetEntryNodes(nodes);

        if (entries.Contains(start))
        {
            // 从入口起单步：所有入口都在会话域内（同优先级入口一并释放，组间按优先级串行）
            _stepEntryNodes.AddRange(entries);
        }
        else
        {
            // 从非入口的中间节点起单步：跳过"执行上游能到达该节点"的入口，
            // 不回头重跑所走过的区域，直接跳转到下一个入口
            _stepEntryNodes.AddRange(entries.Where(e =>
                !FlowExecutor.CanReachByExecution(e, start, conns, nodes)));
        }

        RebuildState();
    }

    /// <summary>执行一个待执行节点，并重建单步前沿（支持并行分支与汇聚）</summary>
    private async Task ExecuteStepAsync(NodeViewModel node, bool restarted)
    {
        if (_stepExecutor == null) return;

        SetExecutionStatus($"正在单步执行节点 '{node.Title}'...");

        var success = false;
        try
        {
            success = await _stepExecutor.StepExecuteNodeAsync(
                node, Nodes.ToList(), Connections.ToList());
        }
        catch (Exception ex)
        {
            SetExecutionStatus($"执行失败: {GetExecutionError(ex)}", isError: true);
        }

        // 执行失败：不推进前沿，保持当前节点选中以便重试
        if (!success)
        {
            ClearSelection();
            SelectNode(node);
            RequestBringNodeIntoView?.Invoke(node);
            if (!HasExecutionError)
                SetExecutionStatus($"节点 '{node.Title}' 执行失败", isError: true);
            return;
        }

        _stepHistory.Add(node);
        _stepExecuted.Add(node.InstanceId);

        // 依据已执行历史重放，重建已触发集合与可执行前沿
        RebuildState();

        // 光标前进：默认选中前沿中的第一个待执行节点（并行时其余节点可按需手动选中再单步）
        var next = _stepReady.FirstOrDefault();
        var current = next ?? node;
        ClearSelection();
        SelectNode(current);

        // 把当前单步位置居中到视野中心，便于用户一眼看到
        RequestBringNodeIntoView?.Invoke(current);

        var prefix = restarted ? "（自选中节点重新开始）" : "";
        if (next == null)
        {
            SetExecutionStatus($"已执行 '{node.Title}'（第 {_stepHistory.Count} 步）{prefix}，流程已执行完毕");
        }
        else
        {
            var parallel = _stepReady.Count > 1 ? $"，并行待执行 {_stepReady.Count} 个" : "";
            SetExecutionStatus(
                $"已执行 '{node.Title}'（第 {_stepHistory.Count} 步）{prefix}，下一步：{next.Title}{parallel}");
        }
    }

    /// <summary>
    /// 依据已执行历史重放，重建"根节点 / 已触发集合 / 可执行前沿"。
    /// 根节点 = 会话起点 + 按优先级规则应释放的入口。
    /// </summary>
    private void RebuildState()
    {
        _stepRoots.Clear();
        if (_stepStartNode != null)
            _stepRoots.Add(_stepStartNode);

        RebuildTriggered();
        RefreshReady();
        ReleasePendingEntries();
    }

    /// <summary>把当前根节点与已执行历史的下游并入"已触发"集合，并重建"已执行"集合</summary>
    private void RebuildTriggered()
    {
        _stepTriggered.Clear();
        _stepExecuted.Clear();

        foreach (var root in _stepRoots)
        {
            if (!_stepTriggered.Contains(root))
                _stepTriggered.Add(root);
        }

        if (_stepExecutor == null) return;

        var nodes = Nodes.ToList();
        var conns = Connections.ToList();

        foreach (var executed in _stepHistory)
        {
            _stepExecuted.Add(executed.InstanceId);

            foreach (var down in _stepExecutor.GetDownstreamNodes(executed, conns, nodes))
            {
                if (!_stepTriggered.Contains(down))
                    _stepTriggered.Add(down);
            }
        }
    }

    /// <summary>
    /// 按优先级释放尚未纳入会话的入口节点，与整流程"分组串行、组内并行"语义一致：
    /// - 已有某优先级的入口在推进时，把同优先级组的其余入口一并释放（同优先级并行单步）；
    /// - 前沿为空（当前组已走完）时，释放剩余入口中优先级最小的一组；
    /// - 若释放后仍无可执行节点，继续释放下一组。
    /// </summary>
    private void ReleasePendingEntries()
    {
        while (true)
        {
            var pending = _stepEntryNodes.Where(e => !_stepRoots.Contains(e)).ToList();
            if (pending.Count == 0) return;

            var minPendingPriority = pending.Min(FlowExecutor.GetEntryPriority);

            var activePriorities = _stepRoots
                .Where(e => _stepEntryNodes.Contains(e))
                .Select(FlowExecutor.GetEntryPriority)
                .ToList();

            var sameGroupInProgress = activePriorities.Count > 0 &&
                                      activePriorities.Min() == minPendingPriority;

            // 前沿还有活可干、且当前不是同一优先级组 → 等待当前组走完
            if (_stepReady.Count > 0 && !sameGroupInProgress) return;

            foreach (var entry in pending.Where(e => FlowExecutor.GetEntryPriority(e) == minPendingPriority))
                _stepRoots.Add(entry);

            RebuildTriggered();
            RefreshReady();

            if (_stepReady.Count > 0) return;
        }
    }

    /// <summary>
    /// 刷新可执行前沿：已触发、未执行，且其"已触发的执行上游"全部执行完毕。
    /// 未触发的上游（例如条件分支未选中的分支、或会话起点之前的部分）不参与等待。
    /// </summary>
    private void RefreshReady()
    {
        _stepReady.Clear();
        if (_stepExecutor == null) return;

        var nodes = Nodes.ToList();
        var conns = Connections.ToList();

        foreach (var candidate in _stepTriggered)
        {
            if (_stepExecuted.Contains(candidate.InstanceId)) continue;

            var sources = FlowExecutor.GetExecutionSourceNodes(candidate, conns, nodes)
                .Where(s => _stepTriggered.Contains(s));

            if (sources.All(s => _stepExecuted.Contains(s.InstanceId)))
                _stepReady.Add(candidate);
        }
    }

    /// <summary>结束单步会话并清空前沿状态（不影响节点执行状态）</summary>
    private void CloseStepSession()
    {
        _stepExecutor?.EndStepSession();
        _stepExecutor = null;
        _stepStartNode = null;
        _stepEntryNodes.Clear();
        _stepRoots.Clear();
        _stepHistory.Clear();
        _stepExecuted.Clear();
        _stepTriggered.Clear();
        _stepReady.Clear();
    }

    /// <summary>展开聚合异常，取最内层真实错误消息</summary>
    private static string GetExecutionError(Exception ex)
    {
        var current = ex;
        while (current is AggregateException agg && agg.InnerExceptions.Count == 1)
            current = agg.InnerException!;
        return current.Message;
    }

}
