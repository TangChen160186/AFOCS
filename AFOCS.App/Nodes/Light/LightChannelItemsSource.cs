using AFOCS.Devices.CameraLight;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Light;

/// <summary>光源控制器通道下拉（通道 A / B / C / D）。</summary>
public class LightChannelItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        foreach (var channel in Enum.GetValues<CameraLightChannel>())
            items.Add(channel, $"通道 {channel}");
        return items;
    }
}
