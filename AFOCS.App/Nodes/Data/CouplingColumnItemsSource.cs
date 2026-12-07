using AFOCS.App.Models;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Data;

/// <summary>
/// 耦合数据「字段」下拉数据源：从「耦合数据记录」配置读取自定义表头（Id 为值、Name 为显示）。
/// </summary>
public class CouplingColumnItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        try
        {
            var config = Task.Run(() => IoC.Get<IConfigService>()
                .LoadAsync<CouplingRecordConfig>()).GetAwaiter().GetResult();
            foreach (var column in config?.Columns ?? [])
                items.Add(column.Id, column.Name);
        }
        catch
        {
            // 服务未就绪时返回空列表
        }
        return items;
    }
}
