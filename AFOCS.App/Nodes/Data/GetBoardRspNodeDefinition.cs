using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Globalization;
using AFOCS.Devices.IspBoard;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Data;

/// <summary>
/// 获取板卡 RSP 节点：实时读取当前工位 ISP 板各通道的 RSP 值并输出。
/// 每个通道对应一个动态输出端口（通道{号}RSP）；可用「输出通道」配置指定要输出的通道，
/// 留空则输出全部通道（端口数量随实际通道数动态调整，未执行前默认 4 个）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.GetBoardRsp", "获取板卡RSP", "数据")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "获取板卡RSP", "数据")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1)]
public class GetBoardRspNodeDefinition : NodeDefinitionBase, IExecutableNode, IDynamicOutputPortNode
{
    private readonly IIspBoardDevice _ispBoard;
    private readonly ILogger _logger;

    /// <summary>未执行前的默认通道数（用于暴露输出端口，便于连线）</summary>
    private const int DefaultChannelCount = 4;

    /// <summary>配置解析出的输出通道（空=输出全部）</summary>
    private int[] _outputChannels = [];

    /// <summary>最近一次执行实际输出的通道号（空=尚未执行）</summary>
    private int[] _channels = [];

    /// <summary>最近一次执行产生的动态输出端口值（按端口名存储，用于跨执行读取）</summary>
    private Dictionary<string, object?> _lastOutputs = new();

    [ImportingConstructor]
    public GetBoardRspNodeDefinition(IIspBoardDevice ispBoard, ILogger logger)
    {
        _ispBoard = ispBoard;
        _logger = logger;
    }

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
        // 端口名按索引稳定命名（Rsp0/Rsp1/...），显示名带实际通道号
        return new PortDefinition($"Rsp{index}", $"通道{ch}RSP", NodePortType.Double);
    }

    public bool TryGetOutputValue(string portName, out object? value)
        => _lastOutputs.TryGetValue(portName, out value);

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        // 实时读取期间停掉后台轮询，避免轮询与本节点并发读写 DUT 相互干扰；读完恢复
        bool wasMonitoring = _ispBoard.IsMonitoring(station);
        if (wasMonitoring)
            _ispBoard.StopMonitoring(station);

        try
        {
            var result = await _ispBoard.ReadRspAsync(station);
            if (!result.IsSuccess)
                throw new InvalidOperationException($"读取板卡 RSP 失败：{result.Message}");

            var all = (result.Data ?? []).OrderBy(d => d.Channel).ToArray();
            var byChannel = all.ToDictionary(d => d.Channel, d => d.RspValue);

            // 输出通道：优先用配置；留空则输出全部实际通道
            var channels = _outputChannels.Length > 0
                ? _outputChannels
                : all.Select(d => d.Channel).ToArray();

            var outputs = new Dictionary<string, object?>();
            for (int i = 0; i < channels.Length; i++)
                outputs[$"Rsp{i}"] = byChannel.GetValueOrDefault(channels[i], double.NaN);

            // 配置了固定通道时端口不变；输出全部时按实际通道刷新端口
            var changed = _outputChannels.Length == 0 && !channels.SequenceEqual(_channels);
            if (_outputChannels.Length == 0)
                _channels = channels;
            _lastOutputs = outputs;

            if (changed)
                DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);

            _logger.Information("获取板卡RSP：{Station} 通道=[{Channels}] 值=[{Values}]",
                station,
                string.Join(", ", channels),
                string.Join(", ", channels.Select(ch => byChannel.GetValueOrDefault(ch, double.NaN).ToString("F3", CultureInfo.InvariantCulture))));

            return outputs;
        }
        finally
        {
            if (wasMonitoring)
                await _ispBoard.StartMonitoring(station);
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
