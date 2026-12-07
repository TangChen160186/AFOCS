using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.App.Models;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Services;

/// <summary>
/// 全局变量服务：维护一批命名变量（每个变量分别保存左、右工位的 double 值），
/// 供流程节点跨流程共享，并通过 <see cref="IConfigService"/> 持久化到 Configs/全局变量.json。
/// 节点读写时按运行时工位取对应工位的值。
/// </summary>
public interface IGlobalVariableService
{
    /// <summary>面板绑定的变量集合（UI 线程访问）。</summary>
    ObservableCollection<GlobalVariableItem> Items { get; }

    /// <summary>按稳定 Id 查找变量（名称可改，Id 才是流程节点绑定用的稳定标识；左右工位共用同一 Id）。</summary>
    GlobalVariableItem? FindById(Guid id);

    /// <summary>按名称查找变量（允许同名，返回第一个）。</summary>
    GlobalVariableItem? FindByName(string name);

    /// <summary>读取指定工位的值；变量不存在时抛出异常。</summary>
    double Get(Guid id, WorkPos station);

    /// <summary>尝试读取指定工位的值。</summary>
    bool TryGetValue(Guid id, WorkPos station, out double value);

    /// <summary>读取指定工位的值；变量不存在时抛出异常。</summary>
    double Get(string name, WorkPos station);

    /// <summary>尝试读取指定工位的值。</summary>
    bool TryGetValue(string name, WorkPos station, out double value);

    /// <summary>按 Id 写入指定工位的值；变量不存在时抛出异常。</summary>
    void Set(Guid id, WorkPos station, double value);

    /// <summary>
    /// 新增变量：一次创建左、右两个工位的值（用于面板新增；允许同名，靠 Id 区分）。
    /// </summary>
    GlobalVariableItem Add(string name, double leftValue, double rightValue = 0);

    bool Remove(GlobalVariableItem? item);

    Task SaveAsync();
}

[Export(typeof(IGlobalVariableService))]
[PartCreationPolicy(CreationPolicy.Shared)]
public class GlobalVariableService : IGlobalVariableService
{
    private readonly IConfigService _configService;
    private readonly ILogger _logger;
    private readonly object _lock = new();

    public ObservableCollection<GlobalVariableItem> Items { get; } = [];

    [ImportingConstructor]
    public GlobalVariableService(IConfigService configService, ILogger logger)
    {
        _configService = configService;
        _logger = logger;
        Load();
    }

    public GlobalVariableItem? FindById(Guid id)
    {
        lock (_lock)
            return Items.FirstOrDefault(x => x.Id == id);
    }

    public GlobalVariableItem? FindByName(string name)
    {
        lock (_lock)
            return Items.FirstOrDefault(x => x.Name == name);
    }

    public bool TryGetValue(Guid id, WorkPos station, out double value)
    {
        var item = FindById(id);
        if (item == null)
        {
            value = 0;
            return false;
        }

        value = item.GetValue(station);
        return true;
    }

    public double Get(Guid id, WorkPos station)
    {
        if (!TryGetValue(id, station, out var value))
            throw new KeyNotFoundException($"全局变量（Id: {id}）不存在，请重新选择");
        return value;
    }

    public bool TryGetValue(string name, WorkPos station, out double value)
    {
        var item = FindByName(name);
        if (item == null)
        {
            value = 0;
            return false;
        }

        value = item.GetValue(station);
        return true;
    }

    public double Get(string name, WorkPos station)
    {
        if (!TryGetValue(name, station, out var value))
            throw new KeyNotFoundException($"全局变量 '{name}' 不存在");
        return value;
    }

    public void Set(Guid id, WorkPos station, double value)
    {
        var item = FindById(id)
            ?? throw new KeyNotFoundException($"全局变量（Id: {id}）不存在，请重新选择");

        // 触发 PropertyChanged → 保存
        item.SetValue(station, value);
    }

    public GlobalVariableItem Add(string name, double leftValue, double rightValue = 0)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("变量名不能为空", nameof(name));

        var item = new GlobalVariableItem
        {
            Name = name,
            // 一次创建即同时具备左右两个工位的值
            LeftValue = leftValue,
            RightValue = rightValue,
        };

        lock (_lock)
        {
            item.PropertyChanged += OnItemPropertyChanged;
            Items.Add(item);
        }

        _ = SaveAsync();
        return item;
    }

    public bool Remove(GlobalVariableItem? item)
    {
        if (item == null)
            return false;

        lock (_lock)
        {
            if (!Items.Remove(item))
                return false;
        }

        item.PropertyChanged -= OnItemPropertyChanged;
        _ = SaveAsync();
        return true;
    }

    public async Task SaveAsync()
    {
        GlobalVariableItem[] snapshot;
        lock (_lock)
            snapshot = Items.ToArray();

        var config = new GlobalVariableConfig { Variables = snapshot.ToList() };
        await _configService.SaveAsync(config);
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GlobalVariableItem.Name)
            or nameof(GlobalVariableItem.LeftValue)
            or nameof(GlobalVariableItem.RightValue))
            _ = SaveAsync();
    }

    private void Load()
    {
        try
        {
            var config = _configService.LoadAsync<GlobalVariableConfig>().GetAwaiter().GetResult();
            if (config?.Variables == null)
                return;

            foreach (var v in config.Variables)
            {
                if (string.IsNullOrWhiteSpace(v.Name))
                    continue;

                v.PropertyChanged += OnItemPropertyChanged;
                Items.Add(v);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "全局变量加载失败");
        }
    }
}
