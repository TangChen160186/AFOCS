using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Framework.Modules.Settings;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Microsoft.Win32;

namespace AFOCS.App.ViewModels.Settings;

/// <summary>左右工位生产信息设置页</summary>
[Export(typeof(ISettingsEditorAsync))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class ProductionInfoSettingsViewModel : Screen, ISettingsEditorAsync
{
    private readonly IConfigService _configService;
    private readonly ProductionInfoConfig _config;

    [ImportingConstructor]
    public ProductionInfoSettingsViewModel(IConfigService configService)
    {
        _configService = configService;
        _config = Task.Run(() => configService.LoadAsync<ProductionInfoConfig>()).GetAwaiter().GetResult()
                  ?? new ProductionInfoConfig();
    }

    public string SettingsPageName => "生产信息";

    public string SettingsPagePath => string.Empty;

    public StationProductionInfo Left => _config.Left;

    public StationProductionInfo Right => _config.Right;

    /// <summary>补偿/生产日志输出目录</summary>
    public string LogDirectory
    {
        get => _config.LogDirectory;
        set { _config.LogDirectory = value; NotifyOfPropertyChange(); }
    }

    public Task ApplyChangesAsync() => _configService.SaveAsync(_config);

    /// <summary>选择补偿/生产日志的输出目录</summary>
    public void BrowseLogDirectory()
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog() != true)
            return;

        LogDirectory = dialog.FolderName;
    }

    // ========== 流程地址选择 ==========

    public void BrowseLeftLogicFlow() => BrowseAndSet(nameof(Left), p => _config.Left.LogicFlowPath = p);

    public void BrowseLeftSafePositionFlow() => BrowseAndSet(nameof(Left), p => _config.Left.SafePositionFlowPath = p);

    public void BrowseLeftHomeFlow() => BrowseAndSet(nameof(Left), p => _config.Left.HomeFlowPath = p);

    public void BrowseLeftGlueDispenseTestFlow() => BrowseAndSet(nameof(Left), p => _config.Left.GlueDispenseTestFlowPath = p);

    public void BrowseLeftRetestFlow() => BrowseAndSet(nameof(Left), p => _config.Left.RetestFlowPath = p);

    public void BrowseLeftShearForceTestFlow() => BrowseAndSet(nameof(Left), p => _config.Left.ShearForceTestFlowPath = p);

    public void BrowseRightLogicFlow() => BrowseAndSet(nameof(Right), p => _config.Right.LogicFlowPath = p);

    public void BrowseRightSafePositionFlow() => BrowseAndSet(nameof(Right), p => _config.Right.SafePositionFlowPath = p);

    public void BrowseRightHomeFlow() => BrowseAndSet(nameof(Right), p => _config.Right.HomeFlowPath = p);

    public void BrowseRightGlueDispenseTestFlow() => BrowseAndSet(nameof(Right), p => _config.Right.GlueDispenseTestFlowPath = p);

    public void BrowseRightRetestFlow() => BrowseAndSet(nameof(Right), p => _config.Right.RetestFlowPath = p);

    public void BrowseRightShearForceTestFlow() => BrowseAndSet(nameof(Right), p => _config.Right.ShearForceTestFlowPath = p);

    private void BrowseAndSet(string propertyName, System.Action<string> setPath)
    {
        var dialog = new OpenFileDialog { Filter = "流程图|*.nflow|所有文件|*.*" };
        if (dialog.ShowDialog() != true)
            return;

        setPath(dialog.FileName);
        NotifyOfPropertyChange(propertyName);
    }
}