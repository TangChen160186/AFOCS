namespace AFOCS.Framework.Framework
{
    /// <summary>
    /// 属性面板「编辑上下文」的全局载体。
    /// <para>
    /// 背景：Xceed PropertyGrid 的 <c>[ItemsSource(typeof(X))]</c> 强制要求 X 具备无参构造函数，
    /// 因此下拉数据源无法通过构造参数拿到当前文档的上下文（例如流程编辑器的工位）。这里用
    /// 单一的当前上下文 + 变更事件绕开该限制：文档通过 <see cref="IPropertiesSource.EditContext"/>
    /// 声明自己的上下文，属性面板在切换文档 / 刷新选中对象时写入本类，
    /// 下拉数据源则在 <c>GetValues()</c> 中读取 <see cref="Current"/>。
    /// </para>
    /// <para>
    /// 本类型刻意保持类型无关（<see cref="object"/>），因为 <c>AFOCS.Framework</c> 不引用业务与基础设施程序集。
    /// </para>
    /// </summary>
    public static class EditContextStore
    {
        private static readonly object Lock = new();
        private static object? _current;

        /// <summary>
        /// 当前编辑上下文（由激活文档提供，类型由提供方与使用方约定）；无文档时为 <c>null</c>。
        /// </summary>
        public static object? Current
        {
            get
            {
                lock (Lock)
                    return _current;
            }
        }

        /// <summary>当前编辑上下文发生变化（含切换文档、同一文档上下文值改变）</summary>
        public static event EventHandler? Changed;

        /// <summary>
        /// 设置当前编辑上下文。值相等（<see cref="object.Equals(object,object)"/>）时不触发事件，
        /// 以避免「刷新 → 写入 → 再刷新」形成递归。
        /// 注意：调用方常返回新装箱的值类型（如枚举），故必须用值比较而非引用比较。
        /// </summary>
        public static void Set(object? context)
        {
            lock (Lock)
            {
                if (Equals(_current, context))
                    return;

                _current = context;
            }

            Changed?.Invoke(null, EventArgs.Empty);
        }
    }
}
