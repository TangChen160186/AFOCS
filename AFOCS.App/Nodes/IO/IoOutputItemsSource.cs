using AFOCS.Devices.IO;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure.Extensions;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.IO;

public class IoOutputItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        foreach (var signal in Enum.GetValues<AllOutputs>())
        {
            // 信号名带 Left_ / Right_ 前缀者只属于对应工位；
            // 无前缀的为通用信号（三色灯、蜂鸣器等），任何工位都可用
            if (!NodeEditContext.AllowsStationPrefix(signal.ToString())) continue;

            items.Add(signal, signal.GetDescription());
        }
        return items;
    }
}