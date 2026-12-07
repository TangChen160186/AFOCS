using System.ComponentModel.Composition;
using System.Windows.Input;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Services;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using ScottPlot;
using Serilog;

namespace AFOCS.App.ViewModels;

public interface IAutoFocusMonitorTool : ITool;

/// <summary>
/// 自动对焦监控面板：订阅自动对焦节点发布的采样消息，
/// 实时绘制「轴位置 → 清晰度分数」曲线，并在搜索结束时标记最佳焦点。
/// </summary>
[Export]
[Export(typeof(IAutoFocusMonitorTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
public class AutoFocusMonitorViewModel : Tool, IAutoFocusMonitorTool, IHandle<AutoFocusSampleMessage>
{
    private readonly ILogger _logger;

    public override PaneLocation PreferredLocation => PaneLocation.Right;
    public override double PreferredWidth => 500;
    public override double PreferredHeight => 350;
    public override string DisplayName => "自动对焦监控";

    /// <summary>曲线图对象（View 加载时通过 WpfPlot.Reset 挂接）</summary>
    public Plot Plot { get; } = new();

    /// <summary>数据更新后触发，View 用于调用 Refresh</summary>
    public event System.Action? PlotUpdated;

    /// <summary>一键适应画布（自动缩放坐标轴到最佳视角）</summary>
    public ICommand AutoScaleCommand { get; }

    private readonly List<double> _xs = [];
    private readonly List<double> _ys = [];
    private ScottPlot.Plottables.Scatter? _series;
    private ScottPlot.Plottables.Scatter? _peakMarker;

    private string _status = "就绪";
    public string StatusText
    {
        get => _status;
        set
        {
            if (Set(ref _status, value))
                NotifyOfPropertyChange(nameof(StatusText));
        }
    }

    [ImportingConstructor]
    public AutoFocusMonitorViewModel(ILogger logger, IEventAggregator events)
    {
        _logger = logger;

        Plot.Axes.Bottom.Label.Text = "位置 (pulse)";
        Plot.Axes.Bottom.Label.FontSize = 10;
        Plot.Axes.Left.Label.Text = "清晰度";
        Plot.Axes.Left.Label.FontSize = 10;
        Plot.Axes.Bottom.TickLabelStyle.FontSize = 9;
        Plot.Axes.Left.TickLabelStyle.FontSize = 9;
        Plot.Legend.IsVisible = false;

        AutoScaleCommand = new RelayCommand(_ =>
        {
            Plot.Axes.AutoScale();
            PlotUpdated?.Invoke();
        });

        events.SubscribeOnUIThread(this);
    }

    public Task HandleAsync(AutoFocusSampleMessage message, CancellationToken cancellationToken)
    {
        switch (message.Type)
        {
            case AutoFocusSampleType.Start:
                _xs.Clear();
                _ys.Clear();
                RemoveSeries();
                RemovePeak();
                StatusText = $"{StationName(message.WorkPos)} 扫描中…";
                break;

            case AutoFocusSampleType.Sample:
                _xs.Add(message.Position);
                _ys.Add(message.Score);
                UpdateSeries();
                break;

            case AutoFocusSampleType.End:
                StatusText = $"{StationName(message.WorkPos)} 最佳位置 {message.BestPosition:F1} pulse，清晰度 {message.BestScore:F3}";
                MarkPeak(message.BestPosition, message.BestScore);
                break;
        }

        PlotUpdated?.Invoke();
        return Task.CompletedTask;
    }

    private static string StationName(WorkPos workPos) => workPos == WorkPos.Left ? "左工位" : "右工位";

    /// <summary>重建清晰度曲线（数据量小，每次全量重建）</summary>
    private void UpdateSeries()
    {
        RemoveSeries();

        if (_xs.Count == 0)
            return;

        var scatter = Plot.Add.Scatter(_xs.ToArray(), _ys.ToArray(), new ScottPlot.Color(0x1F, 0x77, 0xB4));
        scatter.LineWidth = 1.5f;
        _series = scatter;

        Plot.Axes.AutoScale();
    }

    /// <summary>标记最佳焦点位置（红色圆点）</summary>
    private void MarkPeak(double x, double y)
    {
        RemovePeak();

        var marker = Plot.Add.Scatter(new[] { x }, new[] { y }, new ScottPlot.Color(0xD6, 0x27, 0x28));
        marker.MarkerShape = MarkerShape.FilledCircle;
        marker.MarkerSize = 12;
        marker.LineStyle = LineStyle.None;
        _peakMarker = marker;
    }

    private void RemoveSeries()
    {
        if (_series != null)
        {
            Plot.Remove(_series);
            _series = null;
        }
    }

    private void RemovePeak()
    {
        if (_peakMarker != null)
        {
            Plot.Remove(_peakMarker);
            _peakMarker = null;
        }
    }
}
