using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.App.Services;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Services;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

public interface IGlobalVariableTool : ITool;

/// <summary>
/// 全局变量面板：集中查看、新增、删除命名全局变量。
/// 每个变量分别持有左、右工位各自的值（同一 Id，运行时按工位取值），
/// 可在流程中通过「设置全局变量 / 获取全局变量」节点读写。
/// </summary>
[Export]
[Export(typeof(IGlobalVariableTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class GlobalVariableToolViewModel(IGlobalVariableService variableService, IToastService toastService) : Tool, IGlobalVariableTool
{
    private readonly IGlobalVariableService _variableService = variableService;
    private readonly IToastService _toastService = toastService;

    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 430;
    public override double PreferredHeight => 460;
    public override string DisplayName => "全局变量";

    public ObservableCollection<GlobalVariableItem> Items => _variableService.Items;

    private GlobalVariableItem? _selectedItem;
    public GlobalVariableItem? SelectedItem
    {
        get => _selectedItem;
        set => Set(ref _selectedItem, value);
    }

    private string _newName = string.Empty;
    public string NewName
    {
        get => _newName;
        set => Set(ref _newName, value);
    }

    private double _newLeftValue;
    /// <summary>新增变量时左工位的初始值</summary>
    public double NewLeftValue
    {
        get => _newLeftValue;
        set => Set(ref _newLeftValue, value);
    }

    private double _newRightValue;
    /// <summary>新增变量时右工位的初始值</summary>
    public double NewRightValue
    {
        get => _newRightValue;
        set => Set(ref _newRightValue, value);
    }

    public void Add()
    {
        var name = NewName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            _toastService.ShowWarning("变量名不能为空");
            return;
        }

        // 一次创建即同时具备左、右两个工位的值
        _variableService.Add(name, NewLeftValue, NewRightValue);
        NewName = string.Empty;
        NewLeftValue = 0;
        NewRightValue = 0;
    }

    public void RemoveSelected()
    {
        if (SelectedItem != null)
            _variableService.Remove(SelectedItem);
    }
}
