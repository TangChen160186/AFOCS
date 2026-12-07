namespace AFOCS.Framework.Framework
{
    /// <summary>
    /// 供 Document 实现，向共用的"属性"工具面板暴露当前要显示的属性对象。
    /// 节点编辑器返回当前选中节点的 Definition，视觉编辑器返回当前选中流程的配置对象。
    /// </summary>
    public interface IPropertiesSource
    {
        /// <summary>当前要在属性面板中显示的对象（PropertyGrid.SelectedObject）</summary>
        object? SelectedObject { get; }

        /// <summary>选中对象发生变化时触发（属性面板据此刷新）</summary>
        event EventHandler? SelectedObjectChanged;

        /// <summary>
        /// 属性面板在构建下拉数据源时的「编辑上下文」。
        /// <para>
        /// 用于解决 Xceed PropertyGrid 的 <c>[ItemsSource(typeof(X))]</c> 只能无参构造、
        /// 无法感知当前文档状态的问题：文档在此返回自身上下文（例如流程编辑器返回当前工位），
        /// 属性面板会把它写入 <see cref="EditContextStore"/>，下拉数据源即可读取并据此过滤候选项。
        /// </para>
        /// 不需要该能力的文档保持默认 <c>null</c> 即可。
        /// </summary>
        object? EditContext => null;
    }
}
