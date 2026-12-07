using System.ComponentModel.Composition;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Services;
using AFOCS.Framework.Properties;

namespace AFOCS.Framework.Modules.PropertyGrid.ViewModels
{
    [Export(typeof(IPropertyGridTool))]
    public class PropertyGridViewModel : Tool, IPropertyGridTool
    {
        private readonly IShell _shell;
        private IPropertiesSource? _currentSource;

        public override PaneLocation PreferredLocation => PaneLocation.Right;

        private object? _selectedObject;
        public object? SelectedObject
        {
            get => _selectedObject;
            private set => Set(ref _selectedObject, value);
        }

        /// <summary>刷新中的重入保护：见 <see cref="RefreshSelectedObject"/></summary>
        private bool _refreshing;

        [ImportingConstructor]
        public PropertyGridViewModel(IShell shell)
        {
            DisplayName = Resources.PropertiesDisplayName;
            _shell = shell;

            _shell.ActiveDocumentChanged += (_, _) => AttachTo(_shell.ActiveItem as IPropertiesSource);

            // 编辑上下文变化（例如流程编辑器切换工位）时需要重建属性项，
            // 否则下拉数据源不会重新求值，工位相关的候选列表会保持旧内容。
            EditContextStore.Changed += (_, _) => RefreshSelectedObject();

            AttachTo(_shell.ActiveItem as IPropertiesSource);
        }

        private void AttachTo(IPropertiesSource? source)
        {
            if (ReferenceEquals(_currentSource, source))
                return;

            if (_currentSource != null)
                _currentSource.SelectedObjectChanged -= OnSelectedObjectChanged;

            _currentSource = source;

            if (_currentSource != null)
                _currentSource.SelectedObjectChanged += OnSelectedObjectChanged;

            RefreshSelectedObject();
        }

        private void OnSelectedObjectChanged(object? sender, EventArgs e) => RefreshSelectedObject();

        /// <summary>
        /// 先清空再赋值，强制 PropertyGrid 重新读取对象。
        /// 视觉编辑器执行后结果值直接写入属性字段（不触发 PropertyChanged），需要借此刷新显示。
        /// 同时把文档声明的编辑上下文同步到 <see cref="EditContextStore"/>，供下拉数据源过滤候选项。
        /// </summary>
        private void RefreshSelectedObject()
        {
            // EditContextStore.Set 会回调本方法，用重入保护避免重复刷新（外层尚未结束时内层直接返回）
            if (_refreshing)
                return;

            _refreshing = true;
            try
            {
                EditContextStore.Set(_currentSource?.EditContext);

                SelectedObject = null;
                SelectedObject = _currentSource?.SelectedObject;
            }
            finally
            {
                _refreshing = false;
            }
        }
    }
}
