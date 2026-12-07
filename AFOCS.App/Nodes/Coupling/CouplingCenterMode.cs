using System.ComponentModel;
using AFOCS.Infrastructure.Extensions;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Coupling;

/// <summary>耦合中心定位模式</summary>
public enum CouplingCenterMode
{
    /// <summary>峰值模式：取通道最大值对应的位置</summary>
    [Description("峰值")]
    Peak,

    /// <summary>平坦区模式：取通道 value≥max×(1-容差) 区域的位置范围中点</summary>
    [Description("平坦区")]
    FlatRegion,
}

/// <summary>耦合中心定位模式的下拉数据源</summary>
public class CouplingCenterModeItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        foreach (var mode in Enum.GetValues<CouplingCenterMode>())
            items.Add(mode, mode.GetDescription());
        return items;
    }
}
