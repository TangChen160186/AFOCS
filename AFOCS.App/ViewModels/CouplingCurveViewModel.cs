using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Windows.Input;
using System.Windows.Media;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Services;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using ScottPlot;
using Serilog;
using Color = System.Windows.Media.Color;

namespace AFOCS.App.ViewModels;

public interface IRxCouplingCurveLeftTool : ITool;

public interface IRxCouplingCurveRightTool : ITool;

public interface ITxCouplingCurveLeftTool : ITool;

public interface ITxCouplingCurveRightTool : ITool;

/// <summary>
/// 耦合曲线工具基类：按工位 + 来源（RX/TX）订阅耦合采样消息，
/// 把各通道数值曲线实时绘制到 ScottPlot。RX 值为 ISP 板 RSP，TX 值为雅克贝斯控制器光功率。
/// </summary>
public abstract class CouplingCurveViewModelBase : Tool, IHandle<CouplingSampleMessage>
{
    private readonly WorkPos _workPos;
    private readonly CouplingSource _source;
    private readonly ILogger _logger;

    /// <summary>曲线图对象（View 加载时通过 WpfPlot.Reset 挂接）</summary>
    public Plot Plot { get; } = new();

    /// <summary>数据更新后触发，View 用于调用 Refresh</summary>
    public event System.Action? PlotUpdated;

    /// <summary>曲线已整合进工位总览窗口，不再作为独立工具在启动时重新打开</summary>
    public override bool ShouldReopenOnStart => false;

    /// <summary>各通道显示开关（按实际接收到的通道动态生成，数量由节点发送的通道数决定）</summary>
    public ObservableCollection<ChannelToggleItem> ChannelToggles { get; } = [];

    /// <summary>一键适应画布（自动缩放坐标轴到最佳视角）</summary>
    public ICommand AutoScaleCommand { get; }

    /// <summary>
    /// 固定通道调色板（8 色），按通道号取模取色。
    /// 取消勾选重建曲线时颜色保持不变，且与 CheckBox 色块一致。
    /// </summary>
    private static readonly Color[] ChannelPalette =
    [
        Color.FromRgb(0x1F, 0x77, 0xB4), // 蓝
        Color.FromRgb(0xFF, 0x7F, 0x0E), // 橙
        Color.FromRgb(0x2C, 0xA0, 0x2C), // 绿
        Color.FromRgb(0xD6, 0x27, 0x28), // 红
        Color.FromRgb(0x94, 0x67, 0xBD), // 紫
        Color.FromRgb(0x8C, 0x56, 0x4B), // 棕
        Color.FromRgb(0xE3, 0x77, 0xC2), // 粉
        Color.FromRgb(0x7F, 0x7F, 0x7F), // 灰
    ];

    private readonly Dictionary<int, ChannelToggleItem> _toggleByChannel = [];

    // 每通道曲线数据（X=位置脉冲，Y=数值）
    private readonly Dictionary<int, List<double>> _xs = [];
    private readonly Dictionary<int, List<double>> _ys = [];
    private readonly Dictionary<int, ScottPlot.Plottables.Scatter> _series = [];

    protected CouplingCurveViewModelBase(WorkPos workPos, CouplingSource source, ILogger logger, IEventAggregator events)
    {
        _workPos = workPos;
        _source = source;
        _logger = logger;

        Plot.Axes.Bottom.Label.Text = "pos (pulse)";
        Plot.Axes.Bottom.Label.FontSize = 9;
        Plot.Axes.Left.Label.Text = source == CouplingSource.Rx ? "RSP" : "Power";
        Plot.Axes.Left.Label.FontSize = 9;
        Plot.Axes.Bottom.TickLabelStyle.FontSize = 9;
        Plot.Axes.Left.TickLabelStyle.FontSize = 9;
        Plot.Font.Automatic();
        Plot.Legend.IsVisible = false;
        Plot.Legend.FontSize = 10;

        // 通道显示开关不再预创建，收到节点发来的采样数据时按实际通道动态添加
        AutoScaleCommand = new RelayCommand(_ =>
        {
            Plot.Axes.AutoScale();
            PlotUpdated?.Invoke();
        });

        events.SubscribeOnUIThread(this);
    }

    public Task HandleAsync(CouplingSampleMessage message, CancellationToken cancellationToken)
    {
        if (message.WorkPos != _workPos || message.Source != _source)
            return Task.CompletedTask;

        switch (message.Type)
        {
            case CouplingSampleType.Start:
                _xs.Clear();
                _ys.Clear();
                _series.Clear();
                Plot.Clear();
                // 清空上一次的通道开关，本次扫描传入几个通道就只显示几个
                _toggleByChannel.Clear();
                ChannelToggles.Clear();
                break;

            case CouplingSampleType.Sample:
                AppendSample(message);
                break;

            case CouplingSampleType.Batch:
                AppendBatch(message);
                break;

            case CouplingSampleType.End:
                _logger.Information("耦合曲线[{WorkPos}/{Source}] 扫描结束，共 {Count} 点",
                    _workPos, _source, _xs.Values.FirstOrDefault()?.Count ?? 0);
                break;
        }

        PlotUpdated?.Invoke();
        return Task.CompletedTask;
    }

    private void AppendSample(CouplingSampleMessage message)
    {
        foreach (var (channel, value) in message.ChannelValues)
        {
            EnsureToggle(channel);
            if (!_xs.TryGetValue(channel, out var xs))
            {
                xs = [];
                _xs[channel] = xs;
                _ys[channel] = [];
            }
            xs.Add(message.Position);
            _ys[channel].Add(value);
        }

        foreach (var channel in message.ChannelValues.Keys)
        {
            if (_toggleByChannel.TryGetValue(channel, out var item) && item.IsVisible)
                UpdateSeries(channel);
        }

        Plot.Axes.AutoScale();
    }

    /// <summary>批量追加整条曲线（TX 等一次性返回数据的场景），只做一次曲线更新</summary>
    private void AppendBatch(CouplingSampleMessage message)
    {
        foreach (var (channel, values) in message.ChannelSeries)
        {
            EnsureToggle(channel);
            if (!_xs.TryGetValue(channel, out var xs))
            {
                xs = [];
                _xs[channel] = xs;
                _ys[channel] = [];
            }
            xs.AddRange(message.Positions);
            _ys[channel].AddRange(values);
        }

        foreach (var channel in message.ChannelSeries.Keys)
        {
            if (_toggleByChannel.TryGetValue(channel, out var item) && item.IsVisible)
                UpdateSeries(channel);
        }

        Plot.Axes.AutoScale();
    }

    /// <summary>根据通道显示开关增删曲线</summary>
    private void UpdateSeries(int channel)
    {
        bool visible = _toggleByChannel.TryGetValue(channel, out var item) && item.IsVisible;
        bool hasData = _xs.TryGetValue(channel, out var xs) && xs.Count > 0;

        if (_series.Remove(channel, out var old))
            Plot.Remove(old);

        if (visible && hasData)
        {
            // Scatter.Data 只读，数据量小，每次重建曲线更新；颜色固定取通道色
            var wpfColor = ChannelPalette[channel % ChannelPalette.Length];
            var scatter = Plot.Add.Scatter(xs!.ToArray(), _ys[channel].ToArray(),
                new ScottPlot.Color(wpfColor.R, wpfColor.G, wpfColor.B));
            scatter.LegendText = $"CH{channel}";
            _series[channel] = scatter;
        }

        Plot.Axes.AutoScale();
        PlotUpdated?.Invoke();
    }

    /// <summary>确保指定通道的显示开关存在（按实际接收到的通道动态创建）</summary>
    private void EnsureToggle(int channel)
    {
        if (!_toggleByChannel.ContainsKey(channel))
            AddToggle(channel);
    }

    private void AddToggle(int channel)
    {
        var item = new ChannelToggleItem(channel, ChannelPalette[channel % ChannelPalette.Length]);
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ChannelToggleItem.IsVisible))
                UpdateSeries(channel);
        };
        _toggleByChannel[channel] = item;
        ChannelToggles.Add(item);
    }
}

/// <summary>单通道显示开关（CheckBox 数据源），带固定曲线颜色供 UI 色块显示</summary>
public class ChannelToggleItem : PropertyChangedBase
{
    public int Channel { get; }

    public string Display => $"CH{Channel}";

    /// <summary>曲线颜色画刷，用于 CheckBox 旁的色块</summary>
    public Brush Brush { get; }

    private bool _isVisible = true;

    public bool IsVisible
    {
        get => _isVisible;
        set => Set(ref _isVisible, value);
    }

    public ChannelToggleItem(int channel, Color color)
    {
        Channel = channel;
        Brush = new SolidColorBrush(color);
    }
}

[Export]
[Export(typeof(IRxCouplingCurveLeftTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class RxCouplingCurveLeftViewModel(ILogger logger, IEventAggregator events)
    : CouplingCurveViewModelBase(WorkPos.Left, CouplingSource.Rx, logger, events), IRxCouplingCurveLeftTool
{
    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 500;
    public override double PreferredHeight => 300;
    public override string DisplayName => "左工位RX耦合曲线";
}

[Export]
[Export(typeof(IRxCouplingCurveRightTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class RxCouplingCurveRightViewModel(ILogger logger, IEventAggregator events)
    : CouplingCurveViewModelBase(WorkPos.Right, CouplingSource.Rx, logger, events), IRxCouplingCurveRightTool
{
    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 500;
    public override double PreferredHeight => 300;
    public override string DisplayName => "右工位RX耦合曲线";
}

[Export]
[Export(typeof(ITxCouplingCurveLeftTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class TxCouplingCurveLeftViewModel(ILogger logger, IEventAggregator events)
    : CouplingCurveViewModelBase(WorkPos.Left, CouplingSource.Tx, logger, events), ITxCouplingCurveLeftTool
{
    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 500;
    public override double PreferredHeight => 300;
    public override string DisplayName => "左工位TX耦合曲线";
}

[Export]
[Export(typeof(ITxCouplingCurveRightTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class TxCouplingCurveRightViewModel(ILogger logger, IEventAggregator events)
    : CouplingCurveViewModelBase(WorkPos.Right, CouplingSource.Tx, logger, events), ITxCouplingCurveRightTool
{
    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 500;
    public override double PreferredHeight => 300;
    public override string DisplayName => "右工位TX耦合曲线";
}
