using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AFOCS.Framework.Modules.Toolbox;
using AFOCS.Framework.Modules.Toolbox.Models;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.FlowNodeEditor.Views
{
    public partial class NodeEditorDocumentView : UserControl
    {
        private NodeEditorDocumentViewModel? _viewModel;
        private Nodify.NodifyEditor? _editor;
        private bool _suppressSelectionSync;

        /// <summary>大流程节点数阈值：超过时启用更激进的渲染 / 交互优化</summary>
        private const int LargeGraphNodeThreshold = 150;

        /// <summary>Nodify 默认的「实时框选」值（首次加载时记录，因图变小时需要还原）</summary>
        private bool? _defaultRealtimeSelection;

        /// <summary>
        /// Nodify 默认（<c>AutoFocusFirstElement</c> / <c>AutoPanOnNodeFocus</c> 均为 true）会在编辑器获得键盘焦点时
        /// "恢复上次聚焦的节点 / 聚焦第一个节点"，并调用 BringIntoView 把视口移过去。
        /// 这会导致从其它文档切换回本编辑器时视图跳到别的位置，这里关闭该行为。
        /// 两者均为静态属性，必须在此设置（XAML 无法设置静态属性）。
        /// </summary>
        static NodeEditorDocumentView()
        {
            Nodify.NodifyEditor.AutoFocusFirstElement = false;
            Nodify.NodifyEditor.AutoPanOnNodeFocus = false;

            // ===== 大流程（数百节点）渲染优化 =====
            // Nodify 默认阈值：容器数 >= 700 且 缩放 <= 0.27 时，才把整个节点层缓存为位图。
            // 打开大流程后通常用「适应画布」缩小到 0.2~0.4，默认阈值往往刚好达不到，
            // 导致平移 / 缩放时逐节点重绘而卡顿。这里把阈值调低，让缓存更早生效。
            Nodify.NodifyEditor.EnableRenderingContainersOptimizations = true;
            Nodify.NodifyEditor.OptimizeRenderingMinimumContainers = LargeGraphNodeThreshold;
            Nodify.NodifyEditor.OptimizeRenderingZoomOutPercent = 0.5;

            // 拖动优化（Nodify 默认已开启，这里显式声明）：拖动时只改 RenderTransform，
            // 松手时才把坐标提交回 ViewModel，避免大量节点拖动时刷爆属性/绑定。
            Nodify.NodifyEditor.EnableDraggingContainersOptimizations = true;

            // 连接点 Anchor 更新优化：当选中项达到一定数量时，视口外较远的连接点
            // 不再随节点移动实时重算位置（移回视口时会自动同步），大幅降低拖动大量节点时的开销。
            Nodify.Connector.EnableOptimizations = true;
            Nodify.Connector.OptimizeMinimumSelectedItems = 10;
        }

        /// <summary>
        /// 按图的规模自适应调整交互优化。
        /// Nodify 的「实时框选」会在鼠标每次移动时为每个容器做一次相交测试，
        /// 几百个节点时明显掉帧，因此大流程下改为「松开鼠标后一次性提交选择结果」
        /// （Nodify 官方针对大图的建议），小流程保持默认行为不变。
        /// </summary>
        private void ApplyGraphSizedOptimizations()
        {
            if (_editor == null || _viewModel == null) return;

            _defaultRealtimeSelection ??= _editor.EnableRealtimeSelection;

            _editor.EnableRealtimeSelection =
                _defaultRealtimeSelection.Value && _viewModel.Nodes.Count < LargeGraphNodeThreshold;
        }

        public NodeEditorDocumentView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is NodeEditorDocumentViewModel oldVm)
            {
                oldVm.Nodes.CollectionChanged -= OnNodesCollectionChanged;
                foreach (var node in oldVm.Nodes)
                    node.PropertyChanged -= OnNodePropertyChanged;
            }

            if (e.NewValue is NodeEditorDocumentViewModel vm)
            {
                _viewModel = vm;
                vm.Nodes.CollectionChanged += OnNodesCollectionChanged;
                foreach (var node in vm.Nodes)
                    node.PropertyChanged += OnNodePropertyChanged;

                // 编辑器已就绪时立即注入回调（DataContext 可能晚于 Loaded 赋值）
                if (_editor != null)
                    InjectEditorCallbacks(vm);

                ApplyGraphSizedOptimizations();
            }
        }

        /// <summary>注入依赖编辑器实例的回调（适应画布 / 节点居中）</summary>
        private void InjectEditorCallbacks(NodeEditorDocumentViewModel vm)
        {
            if (_editor == null) return;

            vm.RequestFitToScreen = () => _editor.FitToScreen();
            vm.RequestBringNodeIntoView = BringNodeIntoView;
        }

        private void OnNodesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null)
                foreach (NodeViewModel node in e.NewItems)
                    node.PropertyChanged += OnNodePropertyChanged;

            if (e.OldItems != null)
                foreach (NodeViewModel node in e.OldItems)
                    node.PropertyChanged -= OnNodePropertyChanged;

            // 节点数跨越阈值时切换实时框选（值未变化时是空操作）
            ApplyGraphSizedOptimizations();
        }

        private void OnNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(NodeViewModel.IsSelected)) return;
            if (_suppressSelectionSync || _viewModel == null) return;
            if (sender is not NodeViewModel node) return;

            _suppressSelectionSync = true;
            if (node.IsSelected)
                _viewModel.SelectNode(node);
            else
                _viewModel.DeselectNode(node);
            _suppressSelectionSync = false;
        }

        private void Editor_OnLoaded(object sender, RoutedEventArgs e)
        {
            _editor = sender as Nodify.NodifyEditor;
            if (_editor == null) return;

            // 注入「适应画布」/「节点居中」回调（依赖编辑器实例）
            if (_viewModel != null)
                InjectEditorCallbacks(_viewModel);

            ApplyGraphSizedOptimizations();

            // 监听 SelectedItems 的集合变更（支持多选）
            if (_editor.SelectedItems is INotifyCollectionChanged selectedItems)
            {
                selectedItems.CollectionChanged += (_, _) =>
                {
                    if (_viewModel == null || _suppressSelectionSync) return;
                    _suppressSelectionSync = true;
                    _viewModel.ClearSelection();
                    foreach (var item in _editor.SelectedItems)
                    {
                        if (item is NodeViewModel node)
                            _viewModel.SelectNode(node);
                    }
                    _suppressSelectionSync = false;
                };
            }

            // 键盘快捷键
            _editor.PreviewKeyDown += (_, e2) =>
            {
                if (_viewModel == null) return;

                // 复制/粘贴（Ctrl+C / Ctrl+V）
                if (e2.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    _viewModel.CopyNodes();
                    e2.Handled = true;
                }
                else if (e2.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    _viewModel.PasteNodes();
                    e2.Handled = true;
                }
                else if (e2.Key == Key.Delete || e2.Key == Key.Back)
                {
                    if (_viewModel.SelectedNode != null)
                        _viewModel.DeleteSelectedNodeCommand.Execute(null);
                    else if (_viewModel.SelectedConnection != null)
                        _viewModel.DeleteSelectedConnectionCommand.Execute(null);
                    e2.Handled = true;
                }
            };
        }

        /// <summary>小地图缩放：把缩放转发给编辑器</summary>
        private void Editor_OnMinimapZoom(object sender, Nodify.Events.ZoomEventArgs e)
        {
            _editor?.ZoomAtPosition(e.Zoom, e.Location);
        }

        /// <summary>
        /// 把指定节点居中到编辑器视野中心（单步执行时调用）。
        /// 优先使用节点容器的实际尺寸；容器尚未生成时回退到默认尺寸。
        /// </summary>
        private void BringNodeIntoView(NodeViewModel node)
        {
            if (_editor == null) return;

            var size = new Size(160, 60);
            if (_editor.ItemContainerGenerator.ContainerFromItem(node) is Nodify.ItemContainer container &&
                container.ActualSize.Width > 0 && container.ActualSize.Height > 0)
            {
                size = container.ActualSize;
            }

            // BringIntoView(Rect) 会把视口中心移动到该矩形的中心
            _editor.BringIntoView(new Rect(node.Location, size));
        }

        /// <summary>
        /// 双击节点标题栏：若为入口节点则切换折叠 / 展开（隐藏或显示其下游整段流程）。
        /// 非入口节点不做处理，保持默认行为。
        /// </summary>
        private void NodeHeader_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount != 2 || e.ChangedButton != MouseButton.Left) return;
            if (sender is not FrameworkElement element ||
                element.DataContext is not NodeViewModel node ||
                _viewModel == null) return;

            if (_viewModel.ToggleEntryCollapse(node))
                e.Handled = true;
        }

        /// <summary>
        /// 从工具箱拖入节点到画布
        /// </summary>
        private void Editor_OnDrop(object sender, DragEventArgs e)
        {
            if (_viewModel == null || _editor == null) return;

            if (e.Data.GetDataPresent(ToolboxDragDrop.DataFormat))
            {
                var item = e.Data.GetData(ToolboxDragDrop.DataFormat) as ToolboxItem;
                if (item == null) return;

                // 使用 Nodify 内置坐标转换（处理平移和缩放）
                var graphPos = _editor.GetLocationInsideEditor(e);
                var node = _viewModel.CreateNodeFromToolboxType(item.ItemType);
                if (node == null) return;
                node.Location = graphPos;
                _viewModel.Nodes.Add(node);
                _viewModel.IsDirty = true;
            }
        }
    }
}
