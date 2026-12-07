//using System.ComponentModel;
//using System.ComponentModel.Composition;
//using System.Text.Json.Serialization;
//using AFOCS.App.Models;
//using AFOCS.Devices.AkribrisMotion;
//using AFOCS.FlowNodeEditor.Models;
//using AFOCS.FlowNodeEditor.Services;
//using AFOCS.Infrastructure;
//using AFOCS.Infrastructure.Extensions;
//using Caliburn.Micro;
//using Serilog;
//using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

//using AFOCS.Framework.Modules.Toolbox;
//using AFOCS.FlowNodeEditor.ViewModels;

//namespace AFOCS.App.Nodes.Coupling;

///// <summary>
///// TX 单轴耦合节点：调用雅克贝斯控制器单轴找光（AGenData 协议），
///// 沿指定耦合直线轴扫描并采集 4 个通道光功率，用两通道光功率峰值位置差
///// 与通道物理间隙计算倾斜角度（与 RX 单轴耦合一致）。
/////   delta = (peak1 - peak2) / PulsePerUm   (um，带方向)
/////   angle = atan2(delta, GapUm × |ch1 − ch2|) × 180 / π   (度，带符号)
///// 输出：Angle（倾斜角度，度，带符号）、Center（两通道峰值位置的中心，脉冲）。
///// 界面参数与 RX 单轴耦合一致，内部转换为控制器单轴找光参数：
///// StartDistance=-NegativeLengthPulse、StopDistance=+PositiveLengthPulse、
///// SamplingInterval=StepPulse、MaxScanSpeed=MaxReturnSpeed=Speed、
///// SpacingWidthUm=GapUm、AcquireChannel=0b1111（采集全部 4 通道）。
///// 工位由入口节点传入（context["WorkPos"]）。
///// </summary>
//[Export]
//[Export(typeof(INodeDefinition))]
//[PartCreationPolicy(CreationPolicy.NonShared)]
//[NodeDefinition("App.TxSingleAxisCoupling", "TX单轴耦合", "耦合")]
//[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "TX单轴耦合", "耦合")]
//[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
//[method: ImportingConstructor]
//public class TxSingleAxisCouplingNodeDefinition(
//    ILogger logger,
//    IEventAggregator eventAggregator,
//    [ImportMany] IEnumerable<IAkribisMotion> akribisMotions)
//    : NodeDefinitionBase, IExecutableNode, IDynamicOutputPortNode, ICancellableExecutableNode
//{
//    // ========== 输出端口 ==========

//    [JsonIgnore]
//    [ReadOnly(true)]
//    [NodePort("Angle", "角度", NodePortType.Double, false)]
//    [Category("输出")]
//    public double Angle
//    {
//        get;
//        set => Set(ref field, value);
//    }

//    [JsonIgnore]
//    [ReadOnly(true)]
//    [NodePort("Center", "中心位置", NodePortType.Double, false)]
//    [Category("输出")]
//    public double Center
//    {
//        get;
//        set => Set(ref field, value);
//    }

//    // ========== 输入端口 ==========

//    [DisplayName("相邻通道间隙(um)")]
//    [Description("相邻两个通道之间的物理间距")]
//    [Category("输入")]
//    public double GapUm
//    {
//        get;
//        set => Set(ref field, value);
//    } = 200;

//    // ========== 配置属性 ==========

//    [DisplayName("轴")]
//    [ItemsSource(typeof(CouplingXYZAxisItemsSource))]
//    [Category("配置")]
//    public EAxis Axis
//    {
//        get;
//        set => Set(ref field, value);
//    } = EAxis.CouplingLX;

//    [DisplayName("通道1")]
//    [Category("配置")]
//    public int Channel1
//    {
//        get;
//        set => Set(ref field, value);
//    } = 1;

//    [DisplayName("通道2")]
//    [Category("配置")]
//    public int Channel2
//    {
//        get;
//        set => Set(ref field, value);
//    } = 3;

//    [DisplayName("发送通道")]
//    [Description("要发送到曲线图显示的通道号，逗号分隔（如 0,1,2,3）；留空表示全部发送")]
//    [Category("配置")]
//    public string SendChannels
//    {
//        get;
//        set => Set(ref field, value);
//    } = string.Empty;

//    [DisplayName("输出最大值的通道")]
//    [Description("要输出最大值的通道号，逗号分隔（如 0,1,2,3）；留空表示输出全部通道的最大值")]
//    [Category("输出")]
//    public string MaxChannels
//    {
//        get;
//        set
//        {
//            if (Set(ref field, value))
//            {
//                _maxChannels = ParseChannelList(value);
//                DynamicOutputsChanged?.Invoke(this, EventArgs.Empty);
//            }
//        }
//    } = string.Empty;

//    [DisplayName("负方向长度(脉冲)")]
//    [Category("配置")]
//    public int NegativeLengthPulse
//    {
//        get;
//        set => Set(ref field, value);
//    } = 1024;

//    [DisplayName("正方向长度(脉冲)")]
//    [Category("配置")]
//    public int PositiveLengthPulse
//    {
//        get;
//        set => Set(ref field, value);
//    } = 1024;

//    [DisplayName("步长(脉冲)")]
//    [Category("配置")]
//    public int StepPulse
//    {
//        get;
//        set => Set(ref field, value);
//    } = 10;

//    [DisplayName("速度(脉冲/s)")]
//    [Description("耦合扫描速度，同时用于扫描与回归")]
//    [Category("配置")]
//    public int Speed
//    {
//        get;
//        set => Set(ref field, value);
//    } = 204800;

//    [DisplayName("中心定位模式")]
//    [Description("峰值：取通道最大值位置；平坦区：取 value≥max×(1-容差) 区域的位置范围中点")]
//    [ItemsSource(typeof(CouplingCenterModeItemsSource))]
//    [Category("配置")]
//    public CouplingCenterMode CenterMode
//    {
//        get;
//        set => Set(ref field, value);
//    } = CouplingCenterMode.FlatRegion;

//    [DisplayName("平坦区容差")]
//    [Description("平坦区模式下的判定容差，0.05 表示峰值 ±5%")]
//    [Category("配置")]
//    public double FlatTolerance
//    {
//        get;
//        set => Set(ref field, value);
//    } = 0.05;

//    private const double PulsePerUm = 204.8;

//    // ========== 动态输出端口（每通道最大值） ==========

//    /// <summary>解析后的输出最大值通道列表；空数组表示全部通道</summary>
//    private int[] _maxChannels = ParseChannelList(string.Empty);

//    /// <summary>最近一次执行产生的动态输出端口值（用于跨执行读取）</summary>
//    private Dictionary<string, object?> _lastOutputs = new();

//    /// <summary>留空「输出最大值的通道」时的默认通道数（单轴耦合固定采集 4 通道）</summary>
//    private const int DefaultMaxChannelCount = 4;

//    public int DynamicOutputCount => _maxChannels.Length == 0 ? DefaultMaxChannelCount : _maxChannels.Length;

//    public event EventHandler? DynamicOutputsChanged;

//    public INodePortDefinition GetOutputPort(int index)
//    {
//        var channels = _maxChannels.Length == 0
//            ? Enumerable.Range(0, DefaultMaxChannelCount).ToArray()
//            : _maxChannels;
//        var ch = channels[index];
//        // 端口名按索引稳定命名（Max0/Max1/...），配置通道号变化时不失效；显示名带实际通道号
//        return new PortDefinition($"Max{index}", $"通道{ch}最大值", NodePortType.Double);
//    }

//    public bool TryGetOutputValue(string portName, out object? value)
//        => _lastOutputs.TryGetValue(portName, out value);

//    // ========== 执行 ==========

//    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
//        => ExecuteAsync(context, CancellationToken.None);

//    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
//    {
//        // 工位由入口节点传入，未提供时直接报错，避免误用错误工位的轴
//        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
//            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

//        if (!Axis.IsAkribisAxis())
//            throw new InvalidOperationException($"{Axis.GetDescription()}: TX单轴耦合仅支持雅克贝斯耦合直线轴");

//        var (instanceName, akAxis) = Axis.ToAkribis(station);
//        var instances = akribisMotions.ToDictionary(m => m.GetType().Name);
//        if (!instances.TryGetValue(instanceName, out var motion))
//            throw new InvalidOperationException($"{Axis.GetDescription()}: 未找到控制器 {instanceName}");

//        if (NegativeLengthPulse < 0 || PositiveLengthPulse < 0)
//            throw new InvalidOperationException("扫描长度不能为负");
//        if (StepPulse <= 0)
//            throw new InvalidOperationException("步长必须大于 0");
//        if (Channel1 < 0 || Channel1 > 3 || Channel2 <0 || Channel2 > 3)
//            throw new InvalidOperationException("通道1/通道2 必须在 0~3 之间");
//        if (Channel1 == Channel2)
//            throw new InvalidOperationException("通道1 与 通道2 不能相同");
//        if (GapUm <= 0)
//            throw new InvalidOperationException("相邻通道间隙必须大于 0");

//        var args = new SingleAxisCouplingArgs
//        {
//            // AkribisAxisId.X/Y/Z -> 0/1/2 -> 控制器 A/B/C 轴
//            Axis = (int)akAxis,
//            // 采样间距 = 步长
//            SamplingInterval = StepPulse,
//            // 以当前位置为中心，负方向 NegativeLengthPulse、正方向 PositiveLengthPulse
//            StartDistance = -NegativeLengthPulse,
//            StopDistance = PositiveLengthPulse,
//            // 扫描与回归使用同一耦合速度
//            MaxScanSpeed = Speed,
//            MaxReturnSpeed = Speed,
//            // 相邻通道间隙(um) 直接作为控制器间距宽度，内部按 20um=4096 脉冲换算
//            SpacingWidthUm = GapUm,
//            // 0b1111：采集全部 4 个通道
//            AcquireChannel = 0b1111,
//        };

//        var result = await motion.SingleAxisCouplingAsync(args, cancellationToken);
//        if (!result.IsSuccess || result.Data == null)
//            throw new InvalidOperationException($"{Axis.GetDescription()}: {result.Message}");

//        // 扫描完成后把各通道光功率曲线发布给曲线面板
//        PublishCurve(station, result.Data);

//        // 按模式定位通道中心位置：峰值模式用控制器返回的峰值位置，平坦区模式用功率曲线计算范围中点
//        double pos1, pos2;
//        if (CenterMode == CouplingCenterMode.FlatRegion)
//        {
//            if (FlatTolerance <= 0 || FlatTolerance >= 1)
//                throw new InvalidOperationException("平坦区容差必须在 0~1 之间");

//            var channelPower = result.Data.ChannelPower;
//            var axisPositions = result.Data.AxisPositions;
//            if (channelPower == null
//                || !channelPower.TryGetValue(Channel1, out var curve1) || !channelPower.TryGetValue(Channel2, out var curve2)
//                || curve1.Count == 0 || curve2.Count == 0)
//                throw new InvalidOperationException($"{Axis.GetDescription()}: 未获取到通道{Channel1}/{Channel2}的功率数据");

//            pos1 = FlatRegionCenter(axisPositions, curve1, FlatTolerance);
//            pos2 = FlatRegionCenter(axisPositions, curve2, FlatTolerance);
//        }
//        else
//        {
//            var peaks = result.Data.PeakPositions;
//            if (!peaks.TryGetValue(Channel1, out var peak1) || !peaks.TryGetValue(Channel2, out var peak2))
//                throw new InvalidOperationException($"{Axis.GetDescription()}: 未获取到通道{Channel1}/{Channel2}的峰值位置");

//            pos1 = peak1;
//            pos2 = peak2;
//        }

//        // 中心差（带方向）：两通道平坦区中心位置之差换算为物理距离(um)
//        double deltaUm = (pos1 - pos2) / PulsePerUm;

//        // 所选两通道的实际物理间距 = 相邻通道间隙 × 通道序号间隔
//        double channelGapUm = GapUm * Math.Abs(Channel1 - Channel2);

//        // θ = atan2(中心差, 两通道间距)，带符号反映倾斜方向；共中心时角度为 0（表面垂直于扫描轴）
//        double angleDeg = Math.Atan2(deltaUm, channelGapUm) * 180.0 / Math.PI;

//        // 两通道平坦区中心位置的中心（脉冲）
//        double centerPulse = (pos1 + pos2) / 2.0;

//        Angle = angleDeg;
//        Center = centerPulse;
//        logger.Information(
//            "TX单轴耦合：{Axis} ch{Ch1}中心@{P1:F1}, ch{Ch2}中心@{P2:F1}, 中心差={D:F3}um, 两通道间距={Gap}um, 角度={A:F4}°, 中心={C:F1}脉冲",
//            Axis.GetDescription(), Channel1, pos1, Channel2, pos2, deltaUm, channelGapUm, angleDeg, centerPulse);

//        // 组装返回：Angle / Center / 各输出通道最大值（Max{索引}，与端口名一致）
//        var outputs = new Dictionary<string, object?> { ["Angle"] = angleDeg, ["Center"] = centerPulse };
//        var powerChannels = result.Data.ChannelPower?.Keys.OrderBy(k => k).ToArray() ?? [];
//        var maxChannels = _maxChannels.Length > 0 ? _maxChannels : powerChannels;

//        for (int i = 0; i < maxChannels.Length; i++)
//        {
//            var ch = maxChannels[i];
//            double max = double.NaN;
//            if (result.Data.ChannelPower?.TryGetValue(ch, out var curve) == true && curve is { Count: > 0 })
//                max = curve.Max();

//            outputs[$"Max{i}"] = max;
//            logger.Information("TX单轴耦合：通道{Ch} 最大值={Max:F4}", ch, max);
//        }

//        _lastOutputs = outputs;
//        return outputs;
//    }

//    // ==================== 曲线发布 ====================

//    /// <summary>解析「发送通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示全部发送</summary>
//    private int[] ParseSendChannels()
//    {
//        if (string.IsNullOrWhiteSpace(SendChannels))
//            return [];

//        return SendChannels
//            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
//            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
//            .Where(v => v >= 0)
//            .Distinct()
//            .ToArray();
//    }

//    /// <summary>解析「输出最大值的通道」配置：支持中英文逗号/分号/空格分隔；留空返回空数组表示全部通道</summary>
//    private static int[] ParseChannelList(string text)
//    {
//        if (string.IsNullOrWhiteSpace(text))
//            return [];

//        return text
//            .Split(['，', ',', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries)
//            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
//            .Where(v => v >= 0)
//            .Distinct()
//            .ToArray();
//    }

//    /// <summary>计算通道平坦区中心位置：取 value ≥ max×(1-容差) 的采样点，返回其位置范围中点（脉冲）。光功率为正值</summary>
//    private static double FlatRegionCenter(IReadOnlyList<double> positions, IReadOnlyList<double> values, double tolerance)
//    {
//        if (values.Count == 0)
//            throw new InvalidOperationException("通道功率数据为空");

//        double max = values.Max();
//        if (max <= 0)
//            throw new InvalidOperationException("通道功率数据无有效峰值");

//        double threshold = max - tolerance * Math.Abs(max);
//        int minIdx = -1, maxIdx = -1;
//        for (int i = 0; i < values.Count && i < positions.Count; i++)
//        {
//            if (values[i] >= threshold)
//            {
//                if (minIdx < 0) minIdx = i;
//                maxIdx = i;
//            }
//        }

//        if (minIdx < 0)
//            throw new InvalidOperationException("通道平坦区为空");

//        return (positions[minIdx] + positions[maxIdx]) / 2.0;
//    }

//    private void PublishCurve(WorkPos station, AkribisCouplingResult result)
//    {
//        _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
//        {
//            WorkPos = station,
//            Source = CouplingSource.Tx,
//            Type = CouplingSampleType.Start,
//            ValueLabel = "功率",
//        });

//        try
//        {
//            // 只发布配置选中的通道；留空发送全部通道
//            var sendChannels = ParseSendChannels();
//            var channels = result.ChannelPower?
//                .Where(kv => sendChannels.Length == 0 || sendChannels.Contains(kv.Key))
//                .OrderBy(kv => kv.Key)
//                .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<double>)kv.Value);

//            if (channels is { Count: > 0 })
//            {
//                // 数据一次性返回，批量发布全部采样点（X 轴用控制器实际记录的轴位置坐标）
//                _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
//                {
//                    WorkPos = station,
//                    Source = CouplingSource.Tx,
//                    Type = CouplingSampleType.Batch,
//                    Positions = result.AxisPositions,
//                    ChannelSeries = channels,
//                });
//            }
//        }
//        finally
//        {
//            _ = eventAggregator.PublishOnUIThreadAsync(new CouplingSampleMessage
//            {
//                WorkPos = station,
//                Source = CouplingSource.Tx,
//                Type = CouplingSampleType.End,
//            });
//        }
//    }
//}

///// <summary>TX单轴耦合可选择的轴（耦合直线 X/Y/Z）</summary>
//public class CouplingXYZAxisItemsSource : IItemsSource
//{
//    public ItemCollection GetValues()
//    {
//        var items = new ItemCollection();
//        foreach (var axis in new[]
//                 {
//                     EAxis.CouplingLX, EAxis.CouplingLY, EAxis.CouplingLZ,
//                     EAxis.CouplingRX, EAxis.CouplingRY, EAxis.CouplingRZ,
//                 })
//            items.Add(axis, axis.GetDescription());
//        return items;
//    }
//}
