using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Models;
using AFOCS.App.Services.FlatRegionRecord;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.IspBoard;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Caliburn.Micro;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Coupling;

/// <summary>
/// TX 实时单轴耦合节点：沿指定耦合直线轴步进扫描，每个采样点实时读取用户选定槽位的功率计功率（dBm），
/// 把各槽读到的通道数组展平合并成一个一维数组，用两个通道索引（数组索引）取两个通道的值，
/// 以两通道峰值位置差（带方向）与物理间隙计算倾斜角度（与 RX 单轴耦合一致）。
///   delta  = (pos1 - pos2) / PulsePerUm   (um，带方向)
///   angle  = atan2(delta, GapUm × |ch1 − ch2|) × 180 / π   (度，带符号)
/// 输出：Angle（倾斜角度，度，带符号）、Center（两通道峰值位置的中心，脉冲）。
/// 扫描范围：以当前位置为中心，负方向 NegativeLengthPulse、正方向 PositiveLengthPulse（均为脉冲）；
/// 扫描结束（含异常）移回原位。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.TxPowerSingleAxisCoupling", "TX功率单轴耦合", "耦合")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "TX功率单轴耦合", "耦合")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1),
 CategoryOrder("输入", 2),
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class TxPowerSingleAxisCouplingNodeDefinition(
    ILogger logger,
    IEventAggregator eventAggregator,
    [ImportMany] IEnumerable<IAkribisMotion> akribisMotions,
    [ImportMany] IEnumerable<IOpticalPowerMeter> meters,
    IIspBoardDevice ispBoard,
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

    // ========== 配置属性 ==========

    [DisplayName("轴")]
    [ItemsSource(typeof(CouplingXYZAxisItemsSource))]
    [Category("配置")]
    public EAxis Axis
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CouplingLX;

    [DisplayName("读取槽")]
    [Description("要实时读取的功率计槽号，逗号分隔（如 1,2,3,4）；各槽通道数组按槽号顺序展平合并为一个数组")]
    [Category("配置")]
    public string Slots
    {
        get;
        set => Set(ref field, value);
    } = "5";

    [DisplayName("通道索引1")]
    [Description("合并数组的第一个索引（用于计算角度）")]
    [Category("配置")]
    public int Channel1
    {
        get;
        set => Set(ref field, value);
    } = 0;

    [DisplayName("通道索引2")]
    [Description("合并数组的第二个索引（用于计算角度）")]
    [Category("配置")]
    public int Channel2
    {
        get;
        set => Set(ref field, value);
    } = 3;

    [DisplayName("相邻通道间隙(um)")]
    [Description("合并数组中相邻两个索引之间的物理间距")]
    [Category("输入")]
    public double GapUm
    {
        get;
        set => Set(ref field, value);
    } = 200;

    [DisplayName("发送通道")]
    [Description("要发送到曲线图显示的合并数组索引，逗号分隔（如 0,1,2,3）；留空表示全部发送")]
    [Category("配置")]
    public string SendChannels
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    [DisplayName("输出最大值的通道")]
    [Description("要输出最大值的合并数组索引，逗号分隔（如 0,1,2,3）；留空表示输出全部索引的最大值")]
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
    [Description("要保存平坦区数据的合并数组索引，逗号分隔（如 0,1,2,3）；留空表示不保存任何索引")]
    [Category("配置")]
    public string SaveChannels
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    private const double PulsePerUm = 204.8;

    // ========== 动态输出端口（每索引最大值） ==========

    /// <summary>解析后的输出最大值索引列表；空数组表示全部索引</summary>
    private int[] _maxChannels = ParseChannelList(string.Empty);

    /// <summary>最近一次执行产生的动态输出端口值（用于跨执行读取）</summary>
    private Dictionary<string, object?> _lastOutputs = new();

    /// <summary>留空「输出最大值的通道」时的默认端口数量（与 RX 单轴耦合保持一致）</summary>
    private const int DefaultMaxChannelCount = 4;

    public int DynamicOutputCount => _maxChannels.Length == 0 ? DefaultMaxChannelCount : _maxChannels.Length;

    public event EventHandler? DynamicOutputsChanged;

    public INodePortDefinition GetOutputPort(int index)
    {
        var channels = _maxChannels.Length == 0
            ? Enumerable.Range(0, DefaultMaxChannelCount).ToArray()
            : _maxChannels;
        var idx = channels[index];
        return new PortDefinition($"Max{index}", $"索引{idx}最大值", NodePortType.Double);
    }

    public bool TryGetOutputValue(string portName, out object? value)
        => _lastOutputs.TryGetValue(portName, out value);

    // ========== 执行 ==========

    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        if (!Axis.IsAkribisAxis())
            throw new InvalidOperationException($"{Axis.GetDescription()}: TX实时单轴耦合仅支持雅克贝斯耦合直线轴");

        var (instanceName, akAxis) = Axis.ToAkribis(station);
        var akribisInstances = akribisMotions.ToDictionary(m => m.GetType().Name);
        if (!akribisInstances.TryGetValue(instanceName, out var motion))
            throw new InvalidOperationException($"{Axis.GetDescription()}: 未找到控制器 {instanceName}");

        var meter = meters.FirstOrDefault(m => m.WorkPos == station);
        if (meter == null)
            throw new InvalidOperationException($"未找到工位 {station} 的功率计实例");

        var slots = ParseSlotList(Slots);
        if (slots.Length == 0)
            throw new InvalidOperationException("必须指定至少一个读取槽");
        if (Channel1 < 0 || Channel2 < 0)
            throw new InvalidOperationException("通道索引不能为负");
        if (Channel1 == Channel2)
            throw new InvalidOperationException("通道索引1 与 通道索引2 不能相同");
        if (NegativeLengthPulse < 0 || PositiveLengthPulse < 0)
            throw new InvalidOperationException("扫描长度不能为负");
        if (StepPulse <= 0)
            throw new InvalidOperationException("步长必须大于 0");
        if (GapUm <= 0)
            throw new InvalidOperationException("相邻通道间隙必须大于 0");

        int startPos = GetPosition(motion, akAxis);
        var samples = new List<(int Position, double V1, double V2)>();
        var sendChannels = ParseSendChannels();
        var allSamples = new List<(int Position, int Step, int Index, double Value)>();

        // 输出最大值的通道：优先用配置；留空则取扫描过程中实际出现的合并数组索引
        var maxChannels = _maxChannels.Length > 0 ? _maxChannels : Array.Empty<int>();
        var maxValues = maxChannels.Length > 0
            ? maxChannels.ToDictionary(c => c, _ => double.MinValue)
            : new Dictionary<int, double>();

        // 扫描期间停掉后台轮询，避免轮询与本节点并发读写同一 TCP 连接导致偶发卡住；扫完再恢复
        bool wasMonitoring = meter.IsMonitoring;
        if (wasMonitoring)
            meter.StopMonitoring();

        // 通知曲线图：本次扫描开始（清空重绘）
        _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
        {
            WorkPos = station,
            Source = CouplingSource.Tx,
            Type = CouplingSampleType.Start,
            ValueLabel = "功率(dBm)",
        });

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

                // 读取所有选定槽，把各槽通道数组展平合并为一个一维数组
                var merged = new List<double>();
                foreach (var slot in slots)
                {
                    var readResult = await meter.GetOpmPowerAsync(slot);
                    if (!readResult.IsSuccess || readResult.Data is not { } values)
                        throw new InvalidOperationException($"读取功率计失败(槽位{slot}): {readResult.Message}");
                    merged.AddRange(values);
                }

                var mergedArr = merged.ToArray();
                if (Channel1 >= mergedArr.Length || Channel2 >= mergedArr.Length)
                    throw new InvalidOperationException($"通道索引 {Channel1}/{Channel2} 越界（合并数组长度 {mergedArr.Length}）");

                double v1 = mergedArr[Channel1];
                double v2 = mergedArr[Channel2];

                samples.Add((pos, v1, v2));

                for (int i = 0; i < mergedArr.Length; i++)
                    allSamples.Add((pos, step, i, mergedArr[i]));

                // 留空「输出最大值的通道」时首次读到数据，确定实际索引集合（0..长度-1）
                if (maxChannels.Length == 0)
                {
                    maxChannels = Enumerable.Range(0, mergedArr.Length).ToArray();
                    maxValues = maxChannels.ToDictionary(c => c, _ => double.MinValue);
                }

                foreach (var idx in maxChannels)
                {
                    if (idx < 0 || idx >= mergedArr.Length)
                        throw new InvalidOperationException($"输出最大值的索引 {idx} 越界（合并数组长度 {mergedArr.Length}）");
                    if (mergedArr[idx] > maxValues[idx])
                        maxValues[idx] = mergedArr[idx];
                }

                // 实时发送到曲线图（key 为合并数组索引），只发送配置选中的索引
                var channelValues = new Dictionary<int, double>();
                for (int i = 0; i < mergedArr.Length; i++)
                {
                    if (sendChannels.Length == 0 || sendChannels.Contains(i))
                        channelValues[i] = mergedArr[i];
                }

                _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
                {
                    WorkPos = station,
                    Source = CouplingSource.Tx,
                    Type = CouplingSampleType.Sample,
                    Position = pos,
                    ChannelValues = channelValues,
                });
            }
        }
        finally
        {
            // 扫描结束（含异常）移回原位；取消时保持原位，避免停轴后再次运动
            if (!cancellationToken.IsCancellationRequested)
                await motion.MoveAbsAsync(akAxis, startPos);

            // 恢复后台轮询（若扫描前处于轮询状态）
            if (wasMonitoring)
                await meter.StartMonitoring();

            _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
            {
                WorkPos = station,
                Source = CouplingSource.Tx,
                Type = CouplingSampleType.End,
            });
        }

        // 按模式定位通道中心位置：峰值模式取最大值位置，平坦区模式取 value≥max×(1-容差) 区域的范围中点
        double pos1, pos2;
        if (CenterMode == CouplingCenterMode.FlatRegion)
        {
            if (FlatTolerance <= 0 || FlatTolerance >= 1)
                throw new InvalidOperationException("平坦区容差必须在 0~1 之间");

            pos1 = FlatRegionCenter(samples.Select(s => (Position: s.Position, Value: s.V1)), FlatTolerance);
            pos2 = FlatRegionCenter(samples.Select(s => (Position: s.Position, Value: s.V2)), FlatTolerance);
        }
        else
        {
            pos1 = samples.OrderByDescending(s => s.V1).First().Position;
            pos2 = samples.OrderByDescending(s => s.V2).First().Position;
        }

        // 中心差（带方向）：两通道平坦区中心位置之差换算为物理距离(um)
        double deltaUm = (pos1 - pos2) / PulsePerUm;

        // 两个索引的物理间距 = 相邻通道间隙 × 索引间隔
        double channelGapUm = GapUm * Math.Abs(Channel1 - Channel2);

        // θ = atan2(中心差, 索引间距)，带符号反映倾斜方向；共中心时角度为 0（表面垂直于扫描轴）
        double angleDeg = Math.Atan2(deltaUm, channelGapUm) * 180.0 / Math.PI;

        // 两通道平坦区中心位置的中心（脉冲）
        double centerPulse = (pos1 + pos2) / 2.0;

        Angle = angleDeg;
        Center = centerPulse;
        logger.Information(
            "TX实时单轴耦合：索引{Ch1}中心@{P1:F1}, 索引{Ch2}中心@{P2:F1}, 中心差={D:F3}um, 索引间距={Gap}um, 角度={A:F4}°, 中心={C:F1}脉冲",
            Channel1, pos1, Channel2, pos2, deltaUm, channelGapUm, angleDeg, centerPulse);

        var result = new Dictionary<string, object?> { ["Angle"] = angleDeg, ["Center"] = centerPulse };
        for (int i = 0; i < maxChannels.Length; i++)
        {
            var idx = maxChannels[i];
            var max = maxValues.GetValueOrDefault(idx, double.NaN);
            result[$"Max{i}"] = max;
            logger.Information("TX功率单轴耦合：索引{Idx} 最大值={Max:F4}", idx, max);
        }

        _lastOutputs = result;

        // 保存平坦区数据（勾选时）
        if (SaveFlatRegion)
            await SaveFlatRegionDataAsync(station, allSamples);

        return result;
    }

    private static int GetPosition(IAkribisMotion motion, AkribisAxisId axis) => axis switch
    {
        AkribisAxisId.X => motion.PositionX,
        AkribisAxisId.Y => motion.PositionY,
        AkribisAxisId.Z => motion.PositionZ,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    /// <summary>计算通道平坦区中心位置：取 value ≥ max×(1-容差) 的采样点，返回其位置范围中点（脉冲）。dBm 为负值时按绝对值下降计</summary>
    private static double FlatRegionCenter(IEnumerable<(int Position, double Value)> samples, double tolerance)
    {
        var list = samples.ToList();
        if (list.Count == 0)
            throw new InvalidOperationException("未获取到通道的有效采样数据");

        double max = list.Max(s => s.Value);
        // 正值等价于 max×(1-容差)；负值(如 dBm)则从峰值下降其绝对值的 tolerance
        double threshold = max - tolerance * Math.Abs(max);
        var flat = list.Where(s => s.Value >= threshold).ToList();
        if (flat.Count == 0)
            throw new InvalidOperationException("通道平坦区为空");

        return (flat.Min(s => s.Position) + flat.Max(s => s.Position)) / 2.0;
    }

    /// <summary>解析「读取槽」配置：支持中英文逗号/分号/空格分隔；留空返回空数组</summary>
    private static int[] ParseSlotList(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        return text
            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 1)
            .Distinct()
            .OrderBy(v => v)
            .ToArray();
    }

    /// <summary>解析「发送通道」配置（合并数组索引，>=0）；留空返回空数组表示全部发送</summary>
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

    /// <summary>解析「输出最大值的通道」配置（合并数组索引，>=0）；留空返回空数组表示全部索引</summary>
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

    /// <summary>解析「保存通道」配置（合并数组索引，>=0）；留空返回空数组表示不保存</summary>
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

    /// <summary>取出索引平坦区内的采样点（按位置升序）。dBm 可能为负，按峰值绝对值下降容差判定</summary>
    private static List<(double Position, double Value)> FlatRegionPoints(IEnumerable<(double Position, double Value)> samples, double tolerance)
    {
        var list = samples.ToList();
        if (list.Count == 0)
            throw new InvalidOperationException("未获取到通道的有效采样数据");

        double max = list.Max(s => s.Value);
        double threshold = max - tolerance * Math.Abs(max);
        return list.Where(s => s.Value >= threshold)
                   .OrderBy(s => s.Position)
                   .ToList();
    }

    /// <summary>把各保存索引的平坦区采样点写入本地 CSV（轴坐标、扫描步数、各索引各占一行）</summary>
    private async Task SaveFlatRegionDataAsync(WorkPos station, IReadOnlyList<(int Position, int Step, int Index, double Value)> allSamples)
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

        // 用索引1（角度计算主索引）确定统一的平坦区采样点集合
        var channel1Samples = allSamples
            .Where(s => s.Index == Channel1)
            .OrderBy(s => s.Position)
            .Select(s => ((double)s.Position, s.Value))
            .ToList();

        var flatPoints = FlatRegionPoints(channel1Samples, FlatTolerance);

        var channel1ByPos = allSamples
            .Where(s => s.Index == Channel1)
            .ToDictionary(s => s.Position, s => s);

        var axisPositions = flatPoints.Select(p => p.Position).ToList();
        var stepNumbers = flatPoints.Select(p => channel1ByPos[(int)p.Position].Step).ToList();

        var channelValues = new List<(int Channel, IReadOnlyList<double> Values)>();
        foreach (var idx in saveChannels)
        {
            var byPos = allSamples
                .Where(s => s.Index == idx)
                .ToDictionary(s => s.Position, s => s.Value);

            var values = flatPoints
                .Select(p => byPos.TryGetValue((int)p.Position, out var v) ? v : double.NaN)
                .ToList();
            channelValues.Add((idx, values));
        }

        flatRegionRecordService.AppendRecord(station, sn, "TX", axisPositions, stepNumbers, channelValues);
    }
}
/// <summary>TX单轴耦合可选择的轴（耦合直线 X/Y/Z）</summary>
public class CouplingXYZAxisItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        foreach (var axis in new[]
                 {
                     EAxis.CouplingLX, EAxis.CouplingLY, EAxis.CouplingLZ,
                     EAxis.CouplingRX, EAxis.CouplingRY, EAxis.CouplingRZ,
                 })
            items.Add(axis, axis.GetDescription());
        return items;
    }
}