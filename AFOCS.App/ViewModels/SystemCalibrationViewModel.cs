using System.ComponentModel.Composition;
using AFOCS.App.ViewModels.Settings;
using AFOCS.Framework.Framework;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

public interface ISystemCalibration : IWindow;

/// <summary>
/// 系统校准窗口：承载插损（跳线偏移）补偿配置，按左右工位切换显示对应编辑器。
/// </summary>
[Export]
[Export(typeof(ISystemCalibration))]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class SystemCalibrationViewModel : WindowBase, ISystemCalibration
{
    private readonly JumperOffsetSettingsViewModel _left;
    private readonly JumperOffsetSettingsViewModel _right;

    [ImportingConstructor]
    public SystemCalibrationViewModel(
        JumperOffsetLeftSettingsViewModel left,
        JumperOffsetRightSettingsViewModel right)
    {
        _left = left;
        _right = right;
        UpdateCurrent();
    }

    public override string DisplayName => "系统校准";

    private WorkPos _selectedStation = WorkPos.Left;
    public WorkPos SelectedStation
    {
        get => _selectedStation;
        set
        {
            if (Set(ref _selectedStation, value))
                UpdateCurrent();
        }
    }

    /// <summary>当前工位的插损（跳线偏移）补偿编辑器。</summary>
    public JumperOffsetSettingsViewModel? CurrentSettings { get; private set; }

    private void UpdateCurrent()
    {
        CurrentSettings = SelectedStation == WorkPos.Right ? _right : _left;
        NotifyOfPropertyChange(nameof(CurrentSettings));
    }
}
