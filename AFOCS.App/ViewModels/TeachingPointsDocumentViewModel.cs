using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Windows;
using AFOCS.App.Models;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.Framework.Framework;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using GongSolutions.Wpf.DragDrop;
using Action = System.Action;

namespace AFOCS.App.ViewModels;


// ==================== UI 绑定辅助类型 ====================

public class AxisSelectionItem : PropertyChangedBase
{
    public required EAxis Axis { get; init; }
    public string DisplayName => Axis.GetDescription();

    /// <summary>勾选状态变化回调（用于自动更新示教点轴列表）</summary>
    public Action? OnSelectionChanged { get; set; }

    public bool IsSelected
    {
        get;
        set
        {
            if (Set(ref field, value))
                OnSelectionChanged?.Invoke();
        }
    }
}

public class AxisGroupItem
{
    public string GroupName { get; set; } = string.Empty;
    public ObservableCollection<AxisSelectionItem> Axes { get; set; } = [];
}

public class TeachingPointItem : PropertyChangedBase
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;
}

public class AxisPositionItem : PropertyChangedBase
{
    public Action? OnChanged { get; set; }

    public required EAxis Axis { get; init; }
    public string DisplayName => Axis.GetDescription();

    /// <summary>
    /// 坐标值。<c>null</c> 表示该轴上尚未示教（未「读取坐标」也未手动填写），
    /// 不会被保存，且运行时会被拒绝；界面显示为空框。
    /// </summary>
    public double? Position
    {
        get;
        set
        {
            if (Set(ref field, value))
                OnChanged?.Invoke();
        }
    }
}

// ==================== Document ViewModel ====================

[Export]
public class TeachingPointsDocumentViewModel : Document, IDropTarget
{
    public override string DisplayName { get; set; } = "示教点";

    private readonly IConfigService _configService;
    private readonly IBusAxisDevice _busAxisDevice;
    private readonly Dictionary<string, IAkribisMotion> _akribisInstances = [];

    // ========== 工位 ==========

    private WorkPos _selectedStation = WorkPos.Left;
    public WorkPos SelectedStation
    {
        get => _selectedStation;
        set
        {
            // ⚠️ 必须在 Set 之前记住旧值：SaveCurrentPointData 根据工位决定写入哪一份坐标，
            // 若在外层保存则会把上一工位的坐标写进新工位，造成左右串数据。
            var previous = _selectedStation;
            if (!Set(ref _selectedStation, value)) return;

            SaveCurrentPointData(previous);
            LoadPointData(_selectedTeachingPoint);

            NotifyOfPropertyChange(nameof(StationLabel));
            StatusMessage = $"当前编辑工位: {value.GetDescription()}";
        }
    }

    /// <summary>当前工位的显示名（用于界面提示）</summary>
    public string StationLabel => SelectedStation.GetDescription();

    // ========== 轴列表（静态，16 个角色与工位无关）==========

    public ObservableCollection<AxisSelectionItem> AllAxes { get; } = [];
    public ObservableCollection<AxisGroupItem> StationAxisGroups { get; } = [];



    // ========== 示教点列表（不再按工位过滤：一个名字对应左右两套坐标）==========

    public ObservableCollection<TeachingPointItem> AllPoints { get; } = [];

    private TeachingPointItem? _selectedTeachingPoint;
    public TeachingPointItem? SelectedTeachingPoint
    {
        get => _selectedTeachingPoint;
        set
        {
            if (_selectedTeachingPoint == value) return;
            SaveCurrentPointData();
            _selectedTeachingPoint = value;
            NotifyOfPropertyChange();
            NotifyOfPropertyChange(nameof(IsPointSelected));
            NotifyOfPropertyChange(nameof(CanMoveToSelectedPoint));
            NotifyOfPropertyChange(nameof(PointName));
            LoadPointData(value);

            if (value == null)
                ResetCheckboxesToDefault();
            else
                SyncCheckboxesToPoint(value);
        }
    }

    public bool IsPointSelected => _selectedTeachingPoint != null;

    /// <summary>是否可以执行「运动到示教点」（已选中点且未在忙碌中）</summary>
    public bool CanMoveToSelectedPoint => _selectedTeachingPoint != null && !IsBusy;

    public string PointName
    {
        get => _selectedTeachingPoint?.Name ?? string.Empty;
        set
        {
            if (_selectedTeachingPoint == null || _selectedTeachingPoint.Name == value) return;
            _selectedTeachingPoint.Name = value;
            NotifyOfPropertyChange();
            IsModified = true;
        }
    }

    // ========== 当前编辑点的轴位置 ==========

    public ObservableCollection<AxisPositionItem> CurrentPositions { get; } = [];

    public bool IsModified
    {
        get;
        set => Set(ref field, value);
    }

    public string StatusMessage
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    public bool IsBusy
    {
        get;
        set
        {
            if (Set(ref field, value))
                NotifyOfPropertyChange(nameof(CanMoveToSelectedPoint));
        }
    }

    // pointId → 轴顺序（左右工位共用同一套轴）
    private readonly Dictionary<Guid, List<EAxis>> _pointAxisKeys = [];
    // (pointId, 工位) → (EAxis → position)；稀疏存储，未示教的轴不存在
    private readonly Dictionary<(Guid PointId, WorkPos Station), Dictionary<EAxis, double>> _pointData = [];

    /// <summary>取（示教点, 工位）对应的坐标字典，不存在时创建空字典</summary>
    private Dictionary<EAxis, double> GetPositionMap(Guid pointId, WorkPos station)
    {
        var key = (pointId, station == WorkPos.Right ? WorkPos.Right : WorkPos.Left);
        if (!_pointData.TryGetValue(key, out var map))
        {
            map = [];
            _pointData[key] = map;
        }
        return map;
    }

    private bool _isSyncingAxes;

    // ========== 构造 ==========

    [ImportingConstructor]
    public TeachingPointsDocumentViewModel(
        IConfigService configService,
        IBusAxisDevice busAxisDevice,
        [ImportMany] IEnumerable<IAkribisMotion> akribisMotions)
    {
        _configService = configService;
        _busAxisDevice = busAxisDevice;
        foreach (var motion in akribisMotions)
            _akribisInstances[motion.GetType().Name] = motion;

        InitializeAxes();
        _ = LoadAsync();
    }

    #region 初始化轴列表

    private void InitializeAxes()
    {
        AxisGroupItem _camGroup = new() { GroupName = "相机轴（总线）", Axes = [] };
        AxisGroupItem _thetaGroup = new() { GroupName = "耦合旋转轴（总线）", Axes = [] };
        AxisGroupItem _linearGroup = new() { GroupName = "耦合直线轴（雅克贝斯）", Axes = [] };
        // 相机轴 0–3
        foreach (var axis in Enum.GetValues<EAxis>().Take(4))
        {
            var item = new AxisSelectionItem()
            {
                Axis = axis,
                OnSelectionChanged = OnAxisSelectionChanged,
            };
            AllAxes.Add(item);
            _camGroup.Axes.Add(item);
        }

        // 耦合旋转轴 4–9
        foreach (var axis in Enum.GetValues<EAxis>().Skip(4).Take(6))
        {
            var item = new AxisSelectionItem()
            {
                Axis = axis,
                OnSelectionChanged = OnAxisSelectionChanged,
            };
            AllAxes.Add(item);
            _thetaGroup.Axes.Add(item);
        }

        // 耦合直线轴 10–15
        foreach (var axis in Enum.GetValues<EAxis>().Skip(10).Take(6))
        {
            var item = new AxisSelectionItem()
            {
                Axis = axis,
                OnSelectionChanged = OnAxisSelectionChanged,
            };
            AllAxes.Add(item);
            _linearGroup.Axes.Add(item);
        }
        StationAxisGroups.Add(_camGroup);
        StationAxisGroups.Add(_thetaGroup);
        StationAxisGroups.Add(_linearGroup);
    }

    #endregion



    // ========== 复选框 ↔ 示教点 ==========
    private void SyncCheckboxesToPoint(TeachingPointItem point)
    {
        _isSyncingAxes = true;
        var keys = _pointAxisKeys.TryGetValue(point.Id, out var axisKeys) ? axisKeys : [];
        var keySet = new HashSet<EAxis>(keys);
        foreach (var axis in AllAxes)
            axis.IsSelected = keySet.Contains(axis.Axis);
        _isSyncingAxes = false;
    }

    private void ResetCheckboxesToDefault()
    {
        _isSyncingAxes = true;
        foreach (var axis in AllAxes)
            axis.IsSelected = axis.Axis.IsBusAxis() && axis.Axis >= EAxis.CouplingLThetaX;
        _isSyncingAxes = false;
    }

    private void OnAxisSelectionChanged()
    {
        if (_isSyncingAxes || _selectedTeachingPoint == null) return;

        var newKeys = AllAxes.Where(a => a.IsSelected).Select(a => a.Axis).ToList();
        if (newKeys.Count == 0) return;

        SaveCurrentPointData();

        var id = _selectedTeachingPoint.Id;
        _pointAxisKeys[id] = newKeys;

        // 轴集合左右共用：取消勾选的轴要从两个工位同时移除；
        // 新勾选的轴保持“未示教”（进入坐标表但值为空，待读取/手填）
        var keySet = new HashSet<EAxis>(newKeys);
        foreach (var station in new[] { WorkPos.Left, WorkPos.Right })
        {
            var positions = GetPositionMap(id, station);
            foreach (var axis in positions.Keys.Except(keySet).ToList())
                positions.Remove(axis);
        }

        LoadPointData(_selectedTeachingPoint);
        IsModified = true;
        StatusMessage = $"已更新轴列表: {newKeys.Count} 个轴";
    }

    // ========== 加载 / 保存 ==========

    private async Task LoadAsync()
    {
        IsBusy = true;
        StatusMessage = "加载中...";
        try
        {
            var config = await _configService.LoadAsync<TeachingPointsConfig>();
            if (config == null)
            {
                StatusMessage = "就绪";
                return;
            }

            _pointData.Clear();
            _pointAxisKeys.Clear();
            AllPoints.Clear();

            foreach (var point in config.Points)
            {
                var id = point.Id != Guid.Empty ? point.Id : Guid.NewGuid();
                _pointData[(id, WorkPos.Left)] = new Dictionary<EAxis, double>(point.LeftPositions);
                _pointData[(id, WorkPos.Right)] = new Dictionary<EAxis, double>(point.RightPositions);
                _pointAxisKeys[id] = point.AxisKeys;
                AllPoints.Add(new TeachingPointItem { Id = id, Name = point.Name });
            }

            StatusMessage = $"已加载 {AllPoints.Count} 个示教点";
        }
        catch (Exception ex)
        {
            StatusMessage = $"加载失败: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            IsModified = false;
        }
    }

    public async Task SaveAsync()
    {
        IsBusy = true;
        StatusMessage = "保存中...";
        try
        {
            SaveCurrentPointData();

            var config = new TeachingPointsConfig
            {
                Points = AllPoints.Select(p => new TeachingPointPoco
                {
                    Id = p.Id,
                    Name = p.Name,
                    AxisKeys = _pointAxisKeys.TryGetValue(p.Id, out var keys) ? keys : [],
                    LeftPositions = GetPositionMap(p.Id, WorkPos.Left),
                    RightPositions = GetPositionMap(p.Id, WorkPos.Right),
                }).ToList(),
            };

            if (await _configService.SaveAsync(config))
            {
                IsModified = false;
                StatusMessage = $"已保存 {config.Points.Count} 个示教点";
            }
            else
            {
                StatusMessage = "保存失败";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存失败: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ========== 示教点增删 ==========

    public void AddTeachingPoint()
    {
        // 名字只命名一次，左右工位共用
        var baseName = "示教点";
        var name = baseName;
        var idx = 1;
        while (AllPoints.Any(p => p.Name == name))
            name = $"{baseName}_{++idx}";

        var id = Guid.NewGuid();
        var item = new TeachingPointItem { Id = id, Name = name };
        AllPoints.Add(item);

        _pointAxisKeys[id] = [];
        GetPositionMap(id, WorkPos.Left);
        GetPositionMap(id, WorkPos.Right);

        SelectedTeachingPoint = item;
        IsModified = true;
        StatusMessage = $"已添加: {name}";
    }

    public void DeleteTeachingPoint()
    {
        if (_selectedTeachingPoint == null) return;

        var name = _selectedTeachingPoint.Name;
        var result = MessageBox.Show(
            $"确定要删除示教点 \"{name}\" 吗？此操作不可撤销。",
            "删除确认",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes) return;

        _pointAxisKeys.Remove(_selectedTeachingPoint.Id);
        _pointData.Remove((_selectedTeachingPoint.Id, WorkPos.Left));
        _pointData.Remove((_selectedTeachingPoint.Id, WorkPos.Right));
        AllPoints.Remove(_selectedTeachingPoint);
        SelectedTeachingPoint = null;
        IsModified = true;
        StatusMessage = $"已删除: {name}";
    }

    // ========== 运动到示教点 ==========

    /// <summary>
    /// 运动到当前选中的示教点：把该点关联的所有轴运动到<b>当前工位</b>已示教的绝对位置。
    /// <para>
    /// 双工位坐标分别示教，这里只用当前编辑工位的坐标；
    /// 若该工位有轴未示教则直接拒绝，不会把缺坐标当成 0 而运动到 0 位。
    /// </para>
    /// </summary>
    public async Task MoveToSelectedPoint()
    {
        if (_selectedTeachingPoint == null)
        {
            StatusMessage = "请先选择要运动的示教点";
            return;
        }

        // 先把坐标表上的最新编辑写回内存，保证运动用的是界面上看到的值
        SaveCurrentPointData();

        var point = _selectedTeachingPoint;
        var axisKeys = _pointAxisKeys.TryGetValue(point.Id, out var keys) ? keys : [];
        if (axisKeys.Count == 0)
        {
            StatusMessage = "该示教点没有关联的轴";
            return;
        }

        var positions = GetPositionMap(point.Id, SelectedStation);
        var missing = axisKeys.Where(k => !positions.ContainsKey(k)).ToList();
        if (missing.Count > 0)
        {
            StatusMessage = $"以下轴在{SelectedStation.GetDescription()}尚未示教，已取消运动: "
                            + string.Join("、", missing.Select(a => a.GetDescription()));
            return;
        }

        IsBusy = true;
        StatusMessage = $"正在运动到 \"{point.Name}\"（{SelectedStation.GetDescription()}）...";
        try
        {
            var results = await Task.WhenAll(
                axisKeys.Select(axis => MoveSingleAxisAsync(axis, positions[axis], SelectedStation)));

            var errors = results.Where(r => r != null).Cast<string>().ToList();
            if (errors.Count == 0)
            {
                StatusMessage = $"已到达示教点 \"{point.Name}\"（{SelectedStation.GetDescription()}）";
            }
            else
            {
                StatusMessage = $"部分完成，{errors.Count} 个轴失败: {string.Join("; ", errors)}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"运动异常: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>把单个轴运动到目标绝对位置；返回 null 表示成功，否则为错误描述</summary>
    private async Task<string?> MoveSingleAxisAsync(EAxis axis, double targetPos, WorkPos station)
    {
        try
        {
            if (axis.IsBusAxis())
            {
                var busId = axis.ToBusAxisId(station);
                var moveResult = await _busAxisDevice.MovePmoveAsync(busId, targetPos, posiMode: 1);
                return moveResult.IsSuccess ? null : $"{axis.GetDescription()}: {moveResult.Message}";
            }

            if (axis.IsAkribisAxis())
            {
                var (instanceName, akAxis) = axis.ToAkribis(station);
                if (!_akribisInstances.TryGetValue(instanceName, out var motion))
                    return $"{axis.GetDescription()}: 未找到控制器 {instanceName}";

                var akResult = await motion.MoveAbsAsync(akAxis, (int)targetPos);
                return akResult.IsSuccess ? null : $"{axis.GetDescription()}: {akResult.Message}";
            }

            return $"{axis.GetDescription()}: 未知轴类型";
        }
        catch (Exception ex)
        {
            return $"{axis.GetDescription()}: {ex.Message}";
        }
    }

    // ========== 读取当前坐标 ==========

    public async Task ReadCurrentPosition()
    {
        if (_selectedTeachingPoint == null)
        {
            StatusMessage = "请先选择要读取的示教点";
            return;
        }

        var name = _selectedTeachingPoint.Name;
        if (!_pointAxisKeys.TryGetValue(_selectedTeachingPoint.Id, out var keys) || keys.Count == 0)
        {
            StatusMessage = "该示教点没有关联的轴";
            return;
        }

        IsBusy = true;
        StatusMessage = "读取中...";
        try
        {
            foreach (var item in CurrentPositions)
            {
                if (item.Axis.IsBusAxis())
                    _ = ReadBusAxisAsync(item);
                else if (item.Axis.IsAkribisAxis())
                    ReadAkribisPosition(item);
            }
            IsModified = true;
            StatusMessage = "坐标读取完成";
        }
        catch (Exception ex)
        {
            StatusMessage = $"读取失败: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReadBusAxisAsync(AxisPositionItem item)
    {
        if (!_busAxisDevice.IsConnected) return;
        var busId = item.Axis.ToBusAxisId(SelectedStation);
        var result = await _busAxisDevice.GetPositionAsync(busId);
        if (result.IsSuccess)
            item.Position = result.Data;
    }

    private void ReadAkribisPosition(AxisPositionItem item)
    {
        var (instanceName, akAxis) = item.Axis.ToAkribis(SelectedStation);
        if (!_akribisInstances.TryGetValue(instanceName, out var motion)) return;

        item.Position = akAxis switch
        {
            AkribisAxisId.X => motion.PositionX,
            AkribisAxisId.Y => motion.PositionY,
            AkribisAxisId.Z => motion.PositionZ,
            _ => 0,
        };
    }

    // ========== 内部 ==========

    /// <summary>
    /// 把当前坐标表存回指定工位（不传则存回当前工位）。
    /// 稀疏存储：只写真正有值的轴；未示教的轴不落盘，运行时会被拦截。
    /// </summary>
    private void SaveCurrentPointData(WorkPos? station = null)
    {
        if (_selectedTeachingPoint == null) return;

        var positions = GetPositionMap(_selectedTeachingPoint.Id, station ?? SelectedStation);
        positions.Clear();
        foreach (var item in CurrentPositions)
        {
            if (item.Position.HasValue)
                positions[item.Axis] = item.Position.Value;
        }
    }

    private void LoadPointData(TeachingPointItem? point)
    {
        CurrentPositions.Clear();
        if (point == null) return;

        var keys = _pointAxisKeys.TryGetValue(point.Id, out var axisKeys) ? axisKeys : [];
        var positions = GetPositionMap(point.Id, SelectedStation);

        foreach (var axis in keys)
        {
            CurrentPositions.Add(new AxisPositionItem
            {
                Axis = axis,
                // 未示教 → null，界面显示为空框
                Position = positions.TryGetValue(axis, out var pos) ? pos : null,
                OnChanged = () => IsModified = true,
            });
        }
    }

    // ========== 拖拽排序 ==========

    public void DragOver(IDropInfo dropInfo)
    {
        if (dropInfo.Data is TeachingPointItem or AxisPositionItem)
        {
            dropInfo.Effects = DragDropEffects.Move;
            dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
        }
    }

    public void Drop(IDropInfo dropInfo)
    {
        if (dropInfo.Data is TeachingPointItem dragged)
            DropTeachingPoint(dragged, dropInfo.InsertIndex);
        else if (dropInfo.Data is AxisPositionItem axisItem)
            DropAxisPosition(axisItem, dropInfo.InsertIndex);
    }

    private void DropTeachingPoint(TeachingPointItem dragged, int insertIndex)
    {
        var draggedIdx = AllPoints.IndexOf(dragged);
        if (draggedIdx < 0) return;

        var targetIdx = Math.Min(insertIndex, AllPoints.Count);
        if (draggedIdx < targetIdx)
            targetIdx--;

        if (draggedIdx == targetIdx) return;

        AllPoints.Move(draggedIdx, targetIdx);
        IsModified = true;
        StatusMessage = "示教点已重新排序";
    }

    private void DropAxisPosition(AxisPositionItem axisItem, int insertIndex)
    {
        var draggedIdx = CurrentPositions.IndexOf(axisItem);
        if (draggedIdx < 0 || draggedIdx == insertIndex) return;

        var targetIdx = insertIndex;
        if (draggedIdx < targetIdx)
            targetIdx--;

        if (draggedIdx == targetIdx) return;

        SaveCurrentPointData();
        CurrentPositions.Move(draggedIdx, targetIdx);
        IsModified = true;
        if (_selectedTeachingPoint != null)
        {
            _pointAxisKeys[_selectedTeachingPoint.Id] = CurrentPositions.Select(p => p.Axis).ToList();
        }
    }
}
