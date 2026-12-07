using AFOCS.App.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Motion;

/// <summary>
/// 示教点下拉数据源：从配置读取示教点。
/// 示教点左右工位通用（名字与轴集合共用，只有坐标分左右），因此<b>不按工位过滤</b>；
/// 但若当前工位尚未示教坐标，会在名称后附加提示，避免到运行时才报错。
/// </summary>
public class TeachingPointItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        try
        {
            var config = LoadConfig();

            if (config?.Points != null)
            {
                var station = NodeEditContext.Station;
                foreach (var point in config.Points)
                {
                    var suffix = point.GetMissingAxes(station).Count > 0
                        ? $"（{station.GetDescription()}未示教）"
                        : string.Empty;

                    items.Add(point.Id, $"{point.Name}{suffix}");
                }
            }
        }
        catch
        {

        }
        return items;
    }

    private static TeachingPointsConfig? LoadConfig()
    {
        var configService = IoC.Get<IConfigService>();
        return Task.Run(configService.LoadAsync<TeachingPointsConfig>).GetAwaiter().GetResult();
    }
}