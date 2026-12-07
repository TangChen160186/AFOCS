using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using AFOCS.Devices.IspBoard;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.Framework.Framework;
using AFOCS.Framework.Framework.Services;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Serilog;

namespace AFOCS.App.ViewModels;

public interface ILeftStationMonitorTool : ITool;

public interface IRightStationMonitorTool : ITool;

/// <summary>工位监控行：单个通道的 RSP / MPD_IN / MPD_OUT 值</summary>
public class ChannelValue : PropertyChangedBase
{
    /// <summary>通道号（0 起，设备内部原始值）</summary>
    public int Channel { get; }

    /// <summary>界面显示的通道号（1 起）</summary>
    public int DisplayChannel => Channel + 1;

    private double _rsp;
    public double Rsp
    {
        get => _rsp;
        set => Set(ref _rsp, value);
    }

    private double _mpdIn;
    public double MpdIn
    {
        get => _mpdIn;
        set => Set(ref _mpdIn, value);
    }

    private double _mpdOut;
    public double MpdOut
    {
        get => _mpdOut;
        set => Set(ref _mpdOut, value);
    }

    private double? _tx;
    public double? Tx
    {
        get => _tx;
        set => Set(ref _tx, value);
    }

    private double? _rx;
    public double? Rx
    {
        get => _rx;
        set => Set(ref _rx, value);
    }

    public ChannelValue(int channel) => Channel = channel;
}

/// <summary>
/// 工位 ISP 数据监控面板基类：订阅 ISP Board 轮询事件，
/// 按工位过滤后以"通道竖排"的表格显示 RSP、MPD_IN、MPD_OUT。
/// </summary>
public abstract class IspBoardMonitorViewModelBase : Tool
{
    private readonly IIspBoardDevice _ispBoard;
    private readonly WorkPos _workPos;
    private readonly ILogger _logger;
    private readonly IOpticalPowerMeter? _opticalPowerMeter;

    public ObservableCollection<ChannelValue> Channels { get; } = [];

    protected IspBoardMonitorViewModelBase(
        IIspBoardDevice ispBoard,
        WorkPos workPos,
        ILogger logger,
        IEnumerable<IOpticalPowerMeter> opticalPowerMeters)
    {
        _ispBoard = ispBoard;
        _workPos = workPos;
        _logger = logger;
        _opticalPowerMeter = opticalPowerMeters.FirstOrDefault(m => m.WorkPos == workPos);
        DisplayName = workPos == WorkPos.Left ? "左工位监控" : "右工位监控";

        _ispBoard.RspDataUpdated += OnRspDataUpdated;
        _ispBoard.MpdDataUpdated += OnMpdDataUpdated;

        if (_opticalPowerMeter != null)
            _opticalPowerMeter.DataChanged += OnOpticalPowerDataChanged;
    }

    private void OnOpticalPowerDataChanged(object? sender, OpticalPowerDataChangedEventArgs e)
    {
        var rx = e.Readings
            .Where(r => r.ChannelType == OpticalChannelType.RXReturnLoss)
            .OrderBy(r => r.Slot).ThenBy(r => r.Channel)
            .ToList();
        var tx = e.Readings
            .Where(r => r.ChannelType == OpticalChannelType.TXPower)
            .OrderBy(r => r.Slot).ThenBy(r => r.Channel)
            .ToList();

        Execute.OnUIThread(() =>
        {
            for (int i = 0; i < rx.Count; i++)
                GetOrAddChannel(i).Rx = rx[i].PowerDbm;
            for (int i = 0; i < tx.Count; i++)
                GetOrAddChannel(i).Tx = tx[i].PowerDbm;
        });
    }

    private void OnRspDataUpdated(object? sender, RspData[] data)
    {
        var rows = data.Where(d => d.WorkPos == _workPos).ToArray();
        if (rows.Length == 0)
            return;

        Execute.OnUIThread(() =>
        {
            foreach (var r in rows)
                GetOrAddChannel(r.Channel).Rsp = r.RspValue;
        });
    }

    private void OnMpdDataUpdated(object? sender, MpdData[] data)
    {
        var rows = data.Where(d => d.WorkPos == _workPos).ToArray();
        if (rows.Length == 0)
            return;

        Execute.OnUIThread(() =>
        {
            foreach (var m in rows)
            {
                var channel = GetOrAddChannel(m.Channel);
                channel.MpdIn = m.MpdInValue;
                channel.MpdOut = m.MpdOutValue;
            }
        });
    }

    private ChannelValue GetOrAddChannel(int channel)
    {
        var existing = Channels.FirstOrDefault(c => c.Channel == channel);
        if (existing != null)
            return existing;

        var created = new ChannelValue(channel);
        Channels.Add(created);
        return created;
    }
}

// ==================== 左右工位监控面板 ====================

[Export]
[Export(typeof(ILeftStationMonitorTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class LeftStationMonitorViewModel(
    IIspBoardDevice ispBoard,
    ILogger logger,
    [ImportMany] IEnumerable<IOpticalPowerMeter> opticalPowerMeters)
    : IspBoardMonitorViewModelBase(ispBoard, WorkPos.Left, logger, opticalPowerMeters), ILeftStationMonitorTool
{
    public override PaneLocation PreferredLocation => PaneLocation.Left;
    public override double PreferredWidth => 360;
    public override double PreferredHeight => 420;
}

[Export]
[Export(typeof(IRightStationMonitorTool))]
[PartCreationPolicy(CreationPolicy.Shared)]
[method: ImportingConstructor]
public class RightStationMonitorViewModel(
    IIspBoardDevice ispBoard,
    ILogger logger,
    [ImportMany] IEnumerable<IOpticalPowerMeter> opticalPowerMeters)
    : IspBoardMonitorViewModelBase(ispBoard, WorkPos.Right, logger, opticalPowerMeters), IRightStationMonitorTool
{
    public override PaneLocation PreferredLocation => PaneLocation.Left;
    public override double PreferredWidth => 360;
    public override double PreferredHeight => 420;
}
