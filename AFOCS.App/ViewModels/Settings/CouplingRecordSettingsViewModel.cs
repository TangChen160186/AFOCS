using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Windows.Input;
using AFOCS.App.Models;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Microsoft.Win32;

namespace AFOCS.App.ViewModels.Settings;

/// <summary>耦合数据记录设置页：配置 Excel 表头（自定义列）与通道枚举。</summary>
[Export(typeof(ISettingsEditorAsync))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class CouplingRecordSettingsViewModel : Screen, ISettingsEditorAsync
{
    private readonly IConfigService _configService;
    private readonly CouplingRecordConfig _config;

    public ObservableCollection<CouplingChannel> Channels { get; } = [];
    public ObservableCollection<CouplingColumn> Columns { get; } = [];

    /// <summary>列类型下拉选项</summary>
    public IReadOnlyList<ColumnTypeOption> ColumnTypeOptions { get; } =
    [
        new(CouplingColumnType.Number, "数值"),
        new(CouplingColumnType.Text, "文本"),
    ];

    /// <summary>通道类型下拉选项</summary>
    public IReadOnlyList<ChannelTypeOption> ChannelTypeOptions { get; } =
    [
        new(CouplingChannelType.Rx, "RX"),
        new(CouplingChannelType.Tx, "TX"),
    ];

    public record ColumnTypeOption(CouplingColumnType Value, string Display);
    public record ChannelTypeOption(CouplingChannelType Value, string Display);

    public ICommand AddChannelCommand { get; }
    public ICommand RemoveChannelCommand { get; }
    public ICommand AddColumnCommand { get; }
    public ICommand RemoveColumnCommand { get; }

    [ImportingConstructor]
    public CouplingRecordSettingsViewModel(IConfigService configService)
    {
        _configService = configService;
        _config = Task.Run(() => configService.LoadAsync<CouplingRecordConfig>()).GetAwaiter().GetResult()
                  ?? new CouplingRecordConfig();

        foreach (var channel in _config.Channels)
            Channels.Add(channel);
        foreach (var column in _config.Columns)
            Columns.Add(column);

        AddChannelCommand = new RelayCommand(() => Channels.Add(new CouplingChannel { Name = $"Ch{Channels.Count + 1}" }));
        RemoveChannelCommand = new RelayCommand<CouplingChannel>(c => { if (c != null) Channels.Remove(c); });
        AddColumnCommand = new RelayCommand(() => Columns.Add(new CouplingColumn { Name = $"字段{Columns.Count + 1}" }));
        RemoveColumnCommand = new RelayCommand<CouplingColumn>(c => { if (c != null) Columns.Remove(c); });
    }

    public string SettingsPageName => "耦合数据记录";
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
        _config.Channels = Channels.ToList();
        _config.Columns = Columns.ToList();
        await _configService.SaveAsync(_config);
    }
}
