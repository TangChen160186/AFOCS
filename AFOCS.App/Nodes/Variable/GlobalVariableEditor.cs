using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using AFOCS.App.Services;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using Xceed.Wpf.Toolkit.PropertyGrid;
using Xceed.Wpf.Toolkit.PropertyGrid.Editors;

namespace AFOCS.App.Nodes.Variable;

/// <summary>
/// 全局变量选择编辑器：属性面板中以 ComboBox 显示「变量名 = 值（工位）」，
/// 选中后以变量 Id（Guid）作为属性值，避免属性面板直接显示 Guid 字符串。
/// <para>
/// 全局变量按左/右工位各自持值，但左右工位共用同一个 Id，因此节点只需绑定一次变量；
/// 下拉里显示的是<b>编辑期工位</b>（流程编辑器工具栏的工位选择器）对应的值。
/// </para>
/// <para>
/// 候选项在编辑器创建时一次性投影；属性面板在切换选中节点 / 切换工位时会重建编辑器，
/// 因此列表会随之刷新（但在面板打开期间于「全局变量」面板新增变量不会即时反映）。
/// </para>
/// </summary>
public class GlobalVariableEditor : ITypeEditor
{
    /// <summary>下拉项：变量 Id（作为属性值）+ 显示文本（名称 = 当前工位值）</summary>
    public sealed record VariableOption(Guid Id, string Text);

    public FrameworkElement ResolveEditor(PropertyItem propertyItem)
    {
        var service = IoC.Get<IGlobalVariableService>();
        var station = NodeEditContext.Station;

        var combo = new ComboBox
        {
            ItemsSource = BuildOptions(service, station),
            MinWidth = 160,
            MaxDropDownHeight = 300,
            ItemTemplate = CreateItemTemplate(),
        };
        combo.SelectedValuePath = nameof(VariableOption.Id);

        var binding = new Binding("Value")
        {
            Source = propertyItem,
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        };
        combo.SetBinding(Selector.SelectedValueProperty, binding);

        return combo;
    }

    private static List<VariableOption> BuildOptions(IGlobalVariableService service, WorkPos station)
        => service.Items
            .Select(v => new VariableOption(
                v.Id,
                $"{v.Name} = {v.GetValue(station)}（{station.GetDescription()}）"))
            .ToList();

    private static DataTemplate CreateItemTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(VariableOption.Text)));
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);

        return new DataTemplate { VisualTree = text };
    }
}
