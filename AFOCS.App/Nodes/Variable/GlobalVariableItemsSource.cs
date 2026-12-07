using AFOCS.App.Services;
using AFOCS.FlowNodeEditor.Services;
using Caliburn.Micro;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Variable;

/// <summary>
/// 全局变量名下拉数据源：从 <see cref="IGlobalVariableService"/> 读取已定义的变量，
/// 显示「名称 = 当前工位值」（全局变量按左右工位各自持值）。
/// <para>备注：当前「设置/获取全局变量」节点使用的是 <see cref="GlobalVariableEditor"/>，本类型暂未被引用。</para>
/// </summary>
public class GlobalVariableItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        try
        {
            var service = IoC.Get<IGlobalVariableService>();
            var station = NodeEditContext.Station;

            foreach (var v in service.Items)
                items.Add(v.Id, $"{v.Name} = {v.GetValue(station)}");
        }
        catch
        {
            // 服务未就绪时返回空列表
        }
        return items;
    }
}
