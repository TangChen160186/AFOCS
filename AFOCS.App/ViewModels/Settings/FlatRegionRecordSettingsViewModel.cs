using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Microsoft.Win32;

namespace AFOCS.App.ViewModels.Settings;

/// <summary>平坦区数据记录设置页：配置平坦区数据 CSV 的输出目录与文件名基名。</summary>
[Export(typeof(ISettingsEditorAsync))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class FlatRegionRecordSettingsViewModel : Screen, ISettingsEditorAsync
{
    private readonly IConfigService _configService;
    private readonly FlatRegionRecordConfig _config;

    [ImportingConstructor]
    public FlatRegionRecordSettingsViewModel(IConfigService configService)
    {
        _configService = configService;
        _config = Task.Run(() => configService.LoadAsync<FlatRegionRecordConfig>()).GetAwaiter().GetResult()
                  ?? new FlatRegionRecordConfig();
    }

    public string SettingsPageName => "平坦区数据记录";
    public string SettingsPagePath => string.Empty;

    public bool Enabled
    {
        get => _config.Enabled;
        set { _config.Enabled = value; NotifyOfPropertyChange(); }
    }

    public string OutputDirectory
    {
        get => _config.OutputDirectory;
        set { _config.OutputDirectory = value; NotifyOfPropertyChange(); }
    }

    public string FileBaseName
    {
        get => _config.FileBaseName;
        set { _config.FileBaseName = value; NotifyOfPropertyChange(); }
    }

    public void BrowseOutputDirectory()
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() != true)
            return;
        OutputDirectory = dialog.FolderName;
    }

    public async Task ApplyChangesAsync()
    {
        await _configService.SaveAsync(_config);
    }
}
