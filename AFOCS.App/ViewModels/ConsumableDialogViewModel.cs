using System.ComponentModel.Composition;
using System.Threading.Tasks;
using AFOCS.App.ViewModels.Settings;
using AFOCS.Framework.Framework;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

/// <summary>
/// 工位总览的耗材弹窗：与耗材设置页同界面，但最大次数与 SN 格式只读，
/// 仅供操作员维护序列号、查看 / 清零使用次数。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class ConsumableDialogViewModel : WindowBase
{
    public ConsumableViewModel Editor { get; }

    [ImportingConstructor]
    public ConsumableDialogViewModel(IConfigService configService)
    {
        Editor = new ConsumableViewModel(configService, canConfigureAdvanced: false);
        DisplayName = "耗材设置";
    }

    public Task CloseDialog() => TryCloseAsync();
}
