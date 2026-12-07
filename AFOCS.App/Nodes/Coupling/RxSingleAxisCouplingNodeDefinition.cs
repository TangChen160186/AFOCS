using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Models;
using AFOCS.App.Services.FlatRegionRecord;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.IspBoard;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Coupling;

/// <summary>
/// RX 单轴耦合节点：沿指定耦合直线轴扫描，每次移动后读取 ISP 板 RSP 值，
/// 记录两个通道 RSP 峰值对应的位置，以两峰值位置差（带方向）与通道物理间隙
/// 计算倾斜角度。由原来的「RX调平耦合」整合而来。
///   delta      = (pos1 - pos2) / PulsePerUm   (um，带方向)
///   angle      = atan2(delta, GapUm × |ch1 − ch2|) × 180 / π   (度，带符号)
/// 输出：Angle（倾斜角度，度，带符号）、Center（两通道峰值位置的中心，脉冲）。
/// 扫描范围：以当前位置为中心，负方向 NegativeLengthPulse、正方向 PositiveLengthPulse（均为脉冲）；
/// 扫描结束（含异常）移回原位。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.RxSingleAxisCoupling", "RX单轴耦合", "耦合")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "RX单轴耦合", "耦合")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1), 
 CategoryOrder("输入", 2),
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class RxSingleAxisCouplingNodeDefinition(
    IIspBoardDevice ispBoard,
    ILogger logger,
    IEventAggregator eventAggregator,
    [ImportMany] IEnumerable<IAkribisMotion> akribisMotions,
    IFlatRegionRecordService flatRegionRecordService)
    : NodeDefinitionBase, IExecutableNode, IDynamicOutputPortNode, ICancellableExecutableNode
{
    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Angle", "角度", NodePortType.Double, false)]
    [Category("输出")]
    public double Angle
    {
        get;
        set => Set(ref field, value);
    }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Center", "中心位置", NodePortType.Double, false)]
    [Category("输出")]
    public double Center
    {
        get;
        set => Set(ref field, value);
    }

    // ========== 输入端口 ==========

    [DisplayName("相邻通道间隙(um)")]
    [Description("相邻两个通道之间的物理间距")]
    [Category("输入")]
    public double GapUm
    {
        get;
        set => Set(ref field, value);
    } = 200;

    // ========== 配置属性 ==========

    [DisplayName("轴")]
    [ItemsSource(typeof(CouplingXYZAxisItemsSource))]
    [Category("配置")]
    public EAxis Axis
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CouplingLY;

    [DisplayName("通道1")]
    [Category("配置")]
    public int Channel1
    {
        get;
        set => Set(ref field, value);
    }

    [DisplayName("通道2")]
    [Category("配置")]
    public int Channel2
    {
        get;
        set => Set(ref field, value);
    } = 3;

    [DisplayName("发送通道")]
    [Description("要发送到曲线图显示的通道号，逗号分隔（如 0,1,2,3）；留空表示全部发送")]
    [Category("配置")]
    public string SendChannels
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    [DisplayName("输出最大值的通道")]
    [Description("要输出最大值的通道号，逗号分隔（如 0,1,2,3）；留空表示输出全部通道的最大值")]
    [Category("输出")]
    public string MaxChannels
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _maxChannels = ParseChannelList(value);
                DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    } = string.Empty;

    [DisplayName("负方向长度(脉冲)")]
    [Category("配置")]
    public int NegativeLengthPulse
    {
        get;
        set => Set(ref field, value);
    } = 20480;

    [DisplayName("正方向长度(脉冲)")]
    [Category("配置")]
    public int PositiveLengthPulse
    {
        get;
        set => Set(ref field, value);
    } = 20480;

    [DisplayName("步长(脉冲)")]
    [Category("配置")]
    public int StepPulse
    {
        get;
        set => Set(ref field, value);
    } = 2048;

    [DisplayName("速度(脉冲/s)")]
    [Description("扫描移动速度，0 表示使用控制器默认速度")]
    [Category("配置")]
    public int Speed
    {
        get;
        set => Set(ref field, value);
    } = 0;

    [DisplayName("延时(ms)")]
    [Category("配置")]
    public int DelayMs
    {
        get;
        set => Set(ref field, value);
    } = 18;

    [DisplayName("中心定位模式")]
    [Description("峰值：取通道最大值位置；平坦区：取 value≥max×(1-容差) 区域的位置范围中点")]
    [ItemsSource(typeof(CouplingCenterModeItemsSource))]
    [Category("配置")]
    public CouplingCenterMode CenterMode
    {
        get;
        set => Set(ref field, value);
    } = CouplingCenterMode.FlatRegion;

    [DisplayName("平坦区容差")]
    [Description("平坦区模式下的判定容差，0.05 表示峰值 ±5%")]
    [Category("配置")]
    public double FlatTolerance
    {
        get;
        set => Set(ref field, value);
    } = 0.05;

    [DisplayName("保存平坦区数据")]
    [Description("勾选后，把各保存通道的平坦区采样点保存到本地 CSV（文件名在「平坦区数据记录」设置页配置）")]
    [Category("配置")]
    public bool SaveFlatRegion
    {
        get;
        set => Set(ref field, value);
    }

    [DisplayName("保存通道")]
    [Description("要保存平坦区数据的通道号，逗号分隔（如 0,1,2,3）；留空表示不保存任何通道")]
    [Category("配置")]
    public string SaveChannels
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    private const double PulsePerUm = 204.8;

    // ========== 动态输出端口（每通道最大值） ==========

    /// <summary>解析后的输出最大值通道列表；空数组表示全部通道</summary>
    private int[] _maxChannels = ParseChannelList(string.Empty);

    /// <summary>最近一次执行产生的动态输出端口值（用于跨执行读取）</summary>
    private Dictionary<string, object?> _lastOutputs = new();

    /// <summary>留空「输出最大值的通道」时的默认通道数（ISP 板固定 4 通道）</summary>
    private const int DefaultMaxChannelCount = 4;

    public int DynamicOutputCount => _maxChannels.Length == 0 ? DefaultMaxChannelCount : _maxChannels.Length;

    public event EventHandler? DynamicOutputsChanged;

    public INodePortDefinition GetOutputPort(int index)
    {
        var channels = _maxChannels.Length == 0
            ? Enumerable.Range(0, DefaultMaxChannelCount).ToArray()
            : _maxChannels;
        var ch = channels[index];
        // 端口名按索引稳定命名（Max0/Max1/...），配置通道号变化时不失效；显示名带实际通道号
        return new PortDefinition($"Max{index}", $"通道{ch}最大值", NodePortType.Double);
    }

    public bool TryGetOutputValue(string portName, out object? value)
        => _lastOutputs.TryGetValue(portName, out value);

    // ========== 执行 ==========

    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        // 工位由入口节点传入，未提供时直接报错，避免误用错误工位的轴
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        if (!Axis.IsAkribisAxis())
            throw new InvalidOperationException($"{Axis.GetDescription()}: RX单轴耦合仅支持雅克贝斯耦合直线轴");

        var (instanceName, akAxis) = Axis.ToAkribis(station);
        var akribisInstances = akribisMotions.ToDictionary(m => m.GetType().Name);
        if (!akribisInstances.TryGetValue(instanceName, out var motion))
            throw new InvalidOperationException($"{Axis.GetDescription()}: 未找到控制器 {instanceName}");

        if (NegativeLengthPulse < 0 || PositiveLengthPulse < 0)
            throw new InvalidOperationException("扫描长度不能为负");
        if (StepPulse <= 0)
            throw new InvalidOperationException("步长必须大于 0");
        if (Channel1 == Channel2)
            throw new InvalidOperationException("通道1 与 通道2 不能相同");
        if (GapUm <= 0)
            throw new InvalidOperationException("相邻通道间隙必须大于 0");

        int startPos = GetPosition(motion, akAxis);
        var samples = new List<(int Position, double Rsp1, double Rsp2)>();
        var sendChannels = ParseSendChannels();
        var allSamples = new List<(int Position, int Step, int Channel, double Value)>();

        // 输出最大值的通道：优先用配置；留空则取扫描过程中实际出现的通道
        var maxChannels = _maxChannels.Length > 0 ? _maxChannels : Array.Empty<int>();
        var maxValues = maxChannels.Length > 0
            ? maxChannels.ToDictionary(c => c, _ => double.MinValue)
            : new Dictionary<int, double>();

        // 通知曲线图：本次扫描开始（清空重绘）
        _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
        {
            WorkPos = station,
            Source = CouplingSource.Rx,
            Type = CouplingSampleType.Start,
            ValueLabel = "RSP",
        });

        // 扫描读取 RSP 期间，停掉后台轮询（MPD/RSP/IPSN 的所有读取）
        bool wasMonitoring = ispBoard.IsMonitoring(station);
        if (wasMonitoring)
            ispBoard.StopMonitoring(station);

        try
        {
            // 以当前位置为中心，负方向扫 NegativeLengthPulse，正方向扫 PositiveLengthPulse
            int step = 1;
            for (int pos = startPos - NegativeLengthPulse; pos <= startPos + PositiveLengthPulse; pos += StepPulse, step++)
            {
                var moveResult = await motion.MoveAbsAsync(akAxis, pos, Speed > 0 ? Speed : null, token: cancellationToken);
                if (!moveResult.IsSuccess)
                    throw new InvalidOperationException($"{Axis.GetDescription()} 移动到 {pos} 失败: {moveResult.Message}");

                if (DelayMs > 0)
                    await Task.Delay(DelayMs, cancellationToken);

                double rsp1 = 0, rsp2 = 0;
                var readResult = await ispBoard.ReadRspAsync(station);
                if (readResult.IsSuccess && readResult.Data is { } data)
                {
         
                    // 留空配置时首次读到数据，确定实际通道集合
                    if (maxChannels.Length == 0)
                    {
                        maxChannels = data.Select(d => d.Channel).Distinct().OrderBy(c => c).ToArray();
                        maxValues = maxChannels.ToDictionary(c => c, _ => double.MinValue);
                    }

                    foreach (var ch in data)
                    {
                        if (ch.Channel == Channel1) rsp1 = ch.RspValue;
                        else if (ch.Channel == Channel2) rsp2 = ch.RspValue;

                        // 记录各输出通道的最大值
                        if (maxValues.TryGetValue(ch.Channel, out var cur) && ch.RspValue > cur)
                            maxValues[ch.Channel] = ch.RspValue;

                        allSamples.Add((pos, step, ch.Channel, ch.RspValue));
                    }

                    // 实时发送到曲线图：只发送配置选中的通道，数量由节点配置决定
                    
                    var channelValues = sendChannels.Length == 0
                        ? data.OrderBy(d => d.Channel).ToDictionary(d => d.Channel, d => d.RspValue)
                        : data.Where(d => sendChannels.Contains(d.Channel))
                              .OrderBy(d => d.Channel)
                              .ToDictionary(d => d.Channel, d => d.RspValue);

                    if (channelValues.Count > 0)
                    {
                        _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
                        {
                            WorkPos = station,
                            Source = CouplingSource.Rx,
                            Type = CouplingSampleType.Sample,
                            Position = pos,
                            ChannelValues = channelValues,
                        });
                    }
                    
                     
                    
                    samples.Add((pos, rsp1, rsp2));
                }

            }
        }
        finally
        {
            // 恢复后台轮询
            if (wasMonitoring)
                await ispBoard.StartMonitoring(station);

            // 扫描结束（含异常）移回原位；取消时保持原位，避免停轴后再次运动
            if (!cancellationToken.IsCancellationRequested)
                await motion.MoveAbsAsync(akAxis, startPos);

            // 通知曲线图：本次扫描结束
            _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
            {
                WorkPos = station,
                Source = CouplingSource.Rx,
                Type = CouplingSampleType.End,
            });
        }

        // 按模式定位通道中心位置：峰值模式取最大值位置，平坦区模式取 value≥max×(1-容差) 区域的范围中点
        double pos1, pos2;
        if (CenterMode == CouplingCenterMode.FlatRegion)
        {
            if (FlatTolerance <= 0 || FlatTolerance >= 1)
                throw new InvalidOperationException("平坦区容差必须在 0~1 之间");

            pos1 = FlatRegionCenter(samples.Select(s => (Position: s.Position, Value: s.Rsp1)), FlatTolerance);
            pos2 = FlatRegionCenter(samples.Select(s => (Position: s.Position, Value: s.Rsp2)), FlatTolerance);
        }
        else
        {
            pos1 = samples.OrderByDescending(s => s.Rsp1).First().Position;
            pos2 = samples.OrderByDescending(s => s.Rsp2).First().Position;
        }

        // 中心差（带方向）：两通道平坦区中心位置之差换算为物理距离(um)
        double deltaUm = (pos1 - pos2) / PulsePerUm;

        // 所选两通道的实际物理间距 = 相邻通道间隙 × 通道序号间隔
        double channelGapUm = GapUm * Math.Abs(Channel1 - Channel2);

        // θ = atan2(中心差, 两通道间距)，带符号反映倾斜方向；共中心时角度为 0（表面垂直于扫描轴）
        double angleDeg = Math.Atan2(deltaUm, channelGapUm) * 180.0 / Math.PI;

        // 两通道平坦区中心位置的中心（脉冲）
        double centerPulse = (pos1 + pos2) / 2.0;

        Angle = angleDeg;
        Center = centerPulse;
        logger.Information(
            "RX单轴耦合：ch1中心@{P1:F1}, ch2中心@{P2:F1}, 中心差={D:F3}um, 两通道间距={Gap}um, 角度={A:F4}°, 中心={C:F1}脉冲",
            pos1, pos2, deltaUm, channelGapUm, angleDeg, centerPulse);

        // 组装返回：Angle / Center / 各输出通道最大值（Max{索引}，与端口名一致）
        var result = new Dictionary<string, object?> { ["Angle"] = angleDeg, ["Center"] = centerPulse };
        for (int i = 0; i < maxChannels.Length; i++)
        {
            var ch = maxChannels[i];
            var max = maxValues.GetValueOrDefault(ch, double.NaN);
            result[$"Max{i}"] = max;
            logger.Information("RX单轴耦合：通道{Ch} 最大值={Max:F4}", ch, max);
        }

        // 保存平坦区数据（勾选时）
        if (SaveFlatRegion)
            await SaveFlatRegionDataAsync(station, allSamples);

        _lastOutputs = result;
        return result;
    }

    private static int GetPosition(IAkribisMotion motion, AkribisAxisId axis) => axis switch
    {
        AkribisAxisId.X => motion.PositionX,
        AkribisAxisId.Y => motion.PositionY,
        AkribisAxisId.Z => motion.PositionZ,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    /// <summary>解析「发送通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示全部发送</summary>
    private int[] ParseSendChannels()
    {
        if (string.IsNullOrWhiteSpace(SendChannels))
            return [];

        return SendChannels
            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 0)
            .Distinct()
            .ToArray();
    }

    /// <summary>解析「输出最大值的通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示全部通道</summary>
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

    /// <summary>计算通道平坦区中心位置：取 value ≥ max×(1-容差) 的采样点，返回其位置范围中点（脉冲）。RSP 有效值恒为正</summary>
    private static double FlatRegionCenter(IEnumerable<(int Position, double Value)> samples, double tolerance)
    {
        var list = samples.ToList();
        if (list.Count == 0)
            throw new InvalidOperationException("未获取到通道的有效采样数据");

        double max = list.Max(s => s.Value);
        if (max <= 0)
            throw new InvalidOperationException("通道采样数据无有效峰值");

        double threshold = max - tolerance * Math.Abs(max);
        var flat = list.Where(s => s.Value >= threshold).ToList();
        if (flat.Count == 0)
            throw new InvalidOperationException("通道平坦区为空");

        return (flat.Min(s => s.Position) + flat.Max(s => s.Position)) / 2.0;
    }

    /// <summary>解析「保存通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示不保存</summary>
    private int[] ParseSaveChannels()
    {
        if (string.IsNullOrWhiteSpace(SaveChannels))
            return [];

        return SaveChannels
            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 0)
            .Distinct()
            .ToArray();
    }

    /// <summary>取出通道平坦区内的采样点（按位置升序）。RSP 有效值恒为正</summary>
    private static List<(double Position, double Value)> FlatRegionPoints(IEnumerable<(double Position, double Value)> samples, double tolerance)
    {
        var list = samples.ToList();
        if (list.Count == 0)
            throw new InvalidOperationException("未获取到通道的有效采样数据");

        double max = list.Max(s => s.Value);
        if (max <= 0)
            throw new InvalidOperationException("通道采样数据无有效峰值");

        double threshold = max - tolerance * Math.Abs(max);
        return list.Where(s => s.Value >= threshold)
                   .OrderBy(s => s.Position)
                   .ToList();
    }

    /// <summary>把各保存通道的平坦区采样点写入本地 CSV（轴坐标、扫描步数、各通道各占一行）</summary>
    private async Task SaveFlatRegionDataAsync(WorkPos station, IReadOnlyList<(int Position, int Step, int Channel, double Value)> allSamples)
    {
        if (FlatTolerance <= 0 || FlatTolerance >= 1)
            throw new InvalidOperationException("平坦区容差必须在 0~1 之间");

        var saveChannels = ParseSaveChannels();
        if (saveChannels.Length == 0)
            return;

        var snResult = await ispBoard.ReadIpsnAsync(station);
        if (!snResult.IsSuccess)
            throw new InvalidOperationException($"保存平坦区数据：读取板卡 SN 失败，{snResult.Message}");

        var sn = snResult.Data?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sn))
            throw new InvalidOperationException("保存平坦区数据：板卡 SN 为空");

        // 用通道1（角度计算主通道）确定统一的平坦区采样点集合
        var channel1Samples = allSamples
            .Where(s => s.Channel == Channel1)
            .OrderBy(s => s.Position)
            .Select(s => ((double)s.Position, s.Value))
            .ToList();

        var flatPoints = FlatRegionPoints(channel1Samples, FlatTolerance);

        var channel1ByPos = allSamples
            .Where(s => s.Channel == Channel1)
            .ToDictionary(s => s.Position, s => s);

        var axisPositions = flatPoints.Select(p => p.Position).ToList();
        var stepNumbers = flatPoints.Select(p => channel1ByPos[(int)p.Position].Step).ToList();

        var channelValues = new List<(int Channel, IReadOnlyList<double> Values)>();
        foreach (var ch in saveChannels)
        {
            var byPos = allSamples
                .Where(s => s.Channel == ch)
                .ToDictionary(s => s.Position, s => s.Value);

            var values = flatPoints
                .Select(p => byPos.TryGetValue((int)p.Position, out var v) ? v : double.NaN)
                .ToList();
            channelValues.Add((ch, values));
        }

        flatRegionRecordService.AppendRecord(station, sn, "RX", axisPositions, stepNumbers, channelValues);
    }
}
