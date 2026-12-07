using System.ComponentModel.Composition;
using System.Threading.Tasks;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels.Settings;

/// <summary>耗材设置页（工具 → 选项）：可配置最大次数与 SN 格式</summary>
[Export(typeof(ISettingsEditorAsync))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class ConsumableSettingsViewModel : Screen, ISettingsEditorAsync
{
    public ConsumableViewModel Editor { get; }

    [ImportingConstructor]
    public ConsumableSettingsViewModel(IConfigService configService)
    {
        Editor = new ConsumableViewModel(configService, canConfigureAdvanced: true);
    }

    public string SettingsPageName => "耗材设置";

    public string SettingsPagePath => string.Empty;

    public Task ApplyChangesAsync() => Editor.Save();
}
