using System.ComponentModel;
using System.Globalization;
using AFOCS.Devices.IspBoard;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Nodes.Data;

/// <summary>
/// 获取板卡 MPD 节点基类：实时读取当前工位 ISP 板各通道的 MPD_IN / MPD_OUT 并输出。
/// MPD_IN 与 MPD_OUT 各有一个子类，仅「TypeId、显示名、取值字段」不同，逻辑完全一致。
/// </summary>
public abstract class GetBoardMpdNodeBase(IIspBoardDevice ispBoard, ILogger logger)
    : NodeDefinitionBase, IExecutableNode, IDynamicOutputPortNode
{
    /// <summary>未执行前的默认通道数（用于暴露输出端口，便于连线）</summary>
    private const int DefaultChannelCount = 4;

    /// <summary>配置解析出的输出通道（空=输出全部）</summary>
    private int[] _outputChannels = [];

    /// <summary>最近一次执行实际输出的通道号（空=尚未执行）</summary>
    private int[] _channels = [];

    /// <summary>最近一次执行产生的动态输出端口值（按端口名存储，用于跨执行读取）</summary>
    private Dictionary<string, object?> _lastOutputs = new();

    /// <summary>是否输出 MPD_IN（false 表示输出 MPD_OUT）。</summary>
    protected abstract bool UseMpdIn { get; }

    /// <summary>端口显示名后缀（MPD_IN / MPD_OUT）。</summary>
    protected abstract string ValueLabel { get; }

    // ========== 配置属性 ==========

    [DisplayName("输出通道")]
    [Description("要输出的通道号，逗号分隔（如 0,1,2,3）；留空表示输出全部通道")]
    [Category("配置")]
    public string OutputChannels
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _outputChannels = ParseChannelList(value);
                DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    } = string.Empty;

    // ========== IDynamicOutputPortNode ==========

    /// <summary>生效的输出通道：配置优先；否则最近一次实际通道；再否则默认 0~N-1</summary>
    private int[] EffectiveChannels
        => _outputChannels.Length > 0 ? _outputChannels
            : _channels.Length > 0 ? _channels
            : Enumerable.Range(0, DefaultChannelCount).ToArray();

    public int DynamicOutputCount => EffectiveChannels.Length;

    public event EventHandler? DynamicOutputsChanged;

    public INodePortDefinition GetOutputPort(int index)
    {
        var ch = EffectiveChannels[index];
        // 端口名按索引稳定命名（Mpd0/Mpd1/...），显示名带实际通道号
        return new PortDefinition($"Mpd{index}", $"通道{ch}{ValueLabel}", NodePortType.Double);
    }

    public bool TryGetOutputValue(string portName, out object? value)
        => _lastOutputs.TryGetValue(portName, out value);

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        // 实时读取期间停掉后台轮询，避免轮询与本节点并发读写 DUT 相互干扰；读完恢复
        bool wasMonitoring = ispBoard.IsMonitoring(station);
        if (wasMonitoring)
            ispBoard.StopMonitoring(station);

        try
        {
            // 按子类类型读取对应一路：MPD_IN 或 MPD_OUT（返回数组下标即通道号）
            var result = UseMpdIn
                ? await ispBoard.ReadMpdInAsync(station)
                : await ispBoard.ReadMpdOutAsync(station);
            if (!result.IsSuccess)
                throw new InvalidOperationException($"读取板卡 {ValueLabel} 失败：{result.Message}");

            var values = result.Data ?? [];

            // 输出通道：优先用配置；留空则输出全部实际通道
            var channels = _outputChannels.Length > 0
                ? _outputChannels
                : Enumerable.Range(0, values.Length).ToArray();

            var outputs = new Dictionary<string, object?>();
            for (int i = 0; i < channels.Length; i++)
                outputs[$"Mpd{i}"] = channels[i] >= 0 && channels[i] < values.Length
                    ? values[channels[i]]
                    : double.NaN;

            // 配置了固定通道时端口不变；输出全部时按实际通道刷新端口
            var changed = _outputChannels.Length == 0 && !channels.SequenceEqual(_channels);
            if (_outputChannels.Length == 0)
                _channels = channels;
            _lastOutputs = outputs;

            if (changed)
                DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);

            logger.Information("获取板卡{Label}：{Station} 通道=[{Channels}] 值=[{Values}]",
                ValueLabel, station,
                string.Join(", ", channels),
                string.Join(", ", channels.Select(ch => (ch >= 0 && ch < values.Length ? values[ch] : double.NaN).ToString("F3", CultureInfo.InvariantCulture))));

            return outputs;
        }
        finally
        {
            if (wasMonitoring)
                await ispBoard.StartMonitoring(station);
        }
    }

    /// <summary>解析「输出通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示全部通道</summary>
    private static int[] ParseChannelList(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        return text
            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 0)
            .Distinct()
            .ToArray();
    }
}
