using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Models;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.Devices.Camera;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using AFOCS.VisionEditor.Models;
using Caliburn.Micro;
using HalconDotNet;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Vision;

/// <summary>
/// 自动对焦节点：控制轴运动并实时采集图像，用 HALCON 计算清晰度分数，
/// 通过「爬山搜索 + 精扫描」定位清晰度峰值位置，最后把轴移回最佳焦点。
/// <para>
/// 闭环流程：运动一步 → 稳定延时（降低运动模糊）→ 采集一帧 → ROI 清晰度评分 →
/// 与历史最高分比较决定是否继续同向运动；越过峰值后在其邻域用更小步长精细搜索。
/// </para>
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.AutoFocus", "自动对焦", "视觉")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "自动对焦", "视觉")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1),
 CategoryOrder("输入", 2),
 CategoryOrder("搜索", 3),
 CategoryOrder("输出", 4)]
public class AutoFocusNodeDefinition : NodeDefinitionBase, IExecutableNode, ICancellableExecutableNode
{
    private readonly ILogger _logger;
    private readonly IBusAxisDevice _busAxisDevice;
    private readonly IEnumerable<IAkribisMotion> _akribisMotions;
    private readonly Dictionary<string, ICamera> _cameraMap;
    private readonly IEventAggregator _eventAggregator;

    [ImportingConstructor]
    public AutoFocusNodeDefinition(
        ILogger logger,
        IBusAxisDevice busAxisDevice,
        IEventAggregator eventAggregator,
        [ImportMany] IEnumerable<IAkribisMotion> akribisMotions,
        [ImportMany] IEnumerable<ICamera> cameras)
    {
        CameraNameRegistry.Register(cameras);
        _logger = logger;
        _busAxisDevice = busAxisDevice;
        _eventAggregator = eventAggregator;
        _akribisMotions = akribisMotions;
        _cameraMap = cameras.ToDictionary(c => c.GetType().GetDescription());
    }

    // ========== 配置属性 ==========

    [DisplayName("对焦轴")]
    [Description("驱动的相机/载物台对焦轴（默认上相机 Z 轴）")]
    [ItemsSource(typeof(FocusAxisItemsSource))]
    [Category("配置")]
    public EAxis Axis
    {
        get;
        set => Set(ref field, value);
    } = EAxis.CamUpZ;

    [DisplayName("相机")]
    [Description("对焦过程中实时取图评分所用的相机")]
    [ItemsSource(typeof(CameraCaptureNodeDefinition.CameraItemsSource))]
    [Category("配置")]
    public string CameraName
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    [DisplayName("清晰度方法")]
    [Description("Tenengrad：sobel 梯度幅值均值，对边缘锐度敏感，抗假峰较好；灰度偏差：ROI 内灰度标准差")]
    [Category("配置")]
    public AutoFocusMethod Method
    {
        get;
        set => Set(ref field, value);
    } = AutoFocusMethod.Tenengrad;

    [JsonIgnore]
    [NodePort("Roi", "ROI", NodePortType.Object, true)]
    [Category("输入")]
    [DisplayName("ROI")]
    [Description("清晰度计算的感兴趣区域；连接上游视觉检测节点可自动使用其模板匹配区域，未连接则使用整幅图像")]
    public Roi? Roi { get; set; }

    // ========== 搜索参数 ==========

    [DisplayName("扫描范围(脉冲)")]
    [Description("从起点向两侧各扫描该距离（覆盖总跨度 2×），由一端到另一端全程扫描取清晰度最大位置")]
    [Category("搜索")]
    public double ScanRange
    {
        get;
        set => Set(ref field, value);
    } = 8000.0;

    [DisplayName("粗搜索步长")]
    [Description("粗扫描阶段每一步的脉冲数，较大以快速定位峰值区域")]
    [Category("搜索")]
    public double CoarseStep
    {
        get;
        set => Set(ref field, value);
    } = 400.0;

    [DisplayName("精搜索步长")]
    [Description("在粗峰值邻域（±粗步长）内做精细扫描的步长，较小以精确锁定焦点")]
    [Category("搜索")]
    public double FineStep
    {
        get;
        set => Set(ref field, value);
    } = 50.0;

    [DisplayName("速度")]
    [Description("运动速度，0 表示使用设备配置的默认速度；非 0 时使用此值作为最大速度")]
    [Category("搜索")]
    public double Speed
    {
        get;
        set => Set(ref field, value);
    } = 0.0;

    [DisplayName("稳定延时(ms)")]
    [Description("每步运动完成后、采集前等待的时间，用于消除残振与运动模糊的干扰")]
    [Category("搜索")]
    public int SettleDelayMs
    {
        get;
        set => Set(ref field, value);
    } = 30;

    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("BestPosition", "最佳位置", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("最佳位置")]
    public double BestPosition { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("BestScore", "最佳清晰度", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("最佳清晰度")]
    public double BestScore { get; set; }

    // ========== 执行 ==========

    Task<Dictionary<string, object?>> IExecutableNode.ExecuteAsync(Dictionary<string, object?> context)
        => ExecuteAsync(context, CancellationToken.None);

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context, CancellationToken cancellationToken)
    {
        if (!context.TryGetValue(FlowExecutor.WorkPosKey, out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var camera = ResolveCamera();

        if (Axis.IsBusAxis())
            await RunBusAxisAsync(station, camera, cancellationToken);
        else if (Axis.IsAkribisAxis())
            await RunAkribisAxisAsync(station, camera, cancellationToken);
        else
            throw new InvalidOperationException($"{Axis.GetDescription()}：未知轴类型");

        _logger.Information("自动对焦完成：{Axis} 最佳位置={BestPosition}，清晰度={BestScore}",
            Axis.GetDescription(), BestPosition, BestScore);

        return new Dictionary<string, object?>
        {
            ["BestPosition"] = BestPosition,
            ["BestScore"] = BestScore,
        };
    }

    // ==================== 总线轴 ====================

    private async Task RunBusAxisAsync(WorkPos station, ICamera camera, CancellationToken ct)
    {
        var busId = Axis.ToBusAxisId(station);
        var posResult = await _busAxisDevice.GetPositionAsync(busId);
        if (!posResult.IsSuccess)
            throw new InvalidOperationException($"读取轴位置失败：{posResult.Message}");

        var useSpeed = Speed != 0;
        await RunSearchAsync(
            station,
            posResult.Data,
            async target =>
            {
                var r = await _busAxisDevice.MovePmoveAsync(busId, target, posiMode: 1, maxVel: useSpeed ? Speed : null);
                if (!r.IsSuccess)
                    throw new InvalidOperationException($"运动失败：{r.Message}");
            },
            camera, ct);
    }

    // ==================== 雅克贝斯轴 ====================

    private async Task RunAkribisAxisAsync(WorkPos station, ICamera camera, CancellationToken ct)
    {
        var (instanceName, akAxis) = Axis.ToAkribis(station);
        var akribisInstances = _akribisMotions.ToDictionary(m => m.GetType().Name);
        if (!akribisInstances.TryGetValue(instanceName, out var motion))
            throw new InvalidOperationException($"{Axis.GetDescription()}：未找到控制器 {instanceName}");

        var start = (double)GetPosition(motion, akAxis);
        var useSpeed = Speed != 0;
        await RunSearchAsync(
            station,
            start,
            async target =>
            {
                var r = await motion.MoveAbsAsync(akAxis, (int)target, speed: useSpeed ? (int)Speed : null, token: ct);
                if (!r.IsSuccess)
                    throw new InvalidOperationException($"运动失败：{r.Message}");
            },
            camera, ct);
    }

    private static int GetPosition(IAkribisMotion motion, AkribisAxisId axis) => axis switch
    {
        AkribisAxisId.X => motion.PositionX,
        AkribisAxisId.Y => motion.PositionY,
        AkribisAxisId.Z => motion.PositionZ,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };

    // ==================== 搜索核心 ====================

    private async Task RunSearchAsync(WorkPos station, double start, Func<double, Task> moveTo, ICamera camera, CancellationToken ct)
    {
        var rangeAbs = Math.Abs(ScanRange);
        var coarseAbs = Math.Abs(CoarseStep);
        var fineAbs = Math.Abs(FineStep);
        if (rangeAbs <= 0) throw new InvalidOperationException("扫描范围必须大于 0");
        if (coarseAbs <= 0) throw new InvalidOperationException("粗搜索步长必须大于 0");
        if (fineAbs <= 0) throw new InvalidOperationException("精搜索步长必须大于 0");

        Publish(station, AutoFocusSampleType.Start);

        BestPosition = start;
        BestScore = await ScoreAtAsync(camera);
        Publish(station, AutoFocusSampleType.Sample, start, BestScore);

        // 阶段一：全范围粗扫描 —— 从一侧扫到另一侧，覆盖起点两侧，记录清晰度最大位置
        var from = start - rangeAbs;
        var to = start + rangeAbs;
        for (var target = from; target <= to + 1e-9; target += coarseAbs)
        {
            await moveTo(target);
            await SettleAsync(ct);

            var score = await ScoreAtAsync(camera);
            Publish(station, AutoFocusSampleType.Sample, target, score);
            if (score > BestScore)
            {
                BestScore = score;
                BestPosition = target;
            }
        }

        // 阶段二：精扫描 —— 在粗峰值邻域（±粗步长）内用小步长扫描
        var fineFrom = BestPosition - coarseAbs;
        var fineTo = BestPosition + coarseAbs;
        for (var target = fineFrom; target <= fineTo + 1e-9; target += fineAbs)
        {
            await moveTo(target);
            await SettleAsync(ct);

            var score = await ScoreAtAsync(camera);
            Publish(station, AutoFocusSampleType.Sample, target, score);
            if (score > BestScore)
            {
                BestScore = score;
                BestPosition = target;
            }
        }

        // 回位到最佳焦点
        await moveTo(BestPosition);
        ct.ThrowIfCancellationRequested();

        Publish(station, AutoFocusSampleType.End, BestPosition, BestScore);
    }

    /// <summary>实时发布对焦采样消息（fire-and-forget，不阻塞运动闭环）</summary>
    private void Publish(WorkPos station, AutoFocusSampleType type, double position = 0, double score = 0)
    {
        _ = _eventAggregator.PublishOnUIThreadAsync(new AutoFocusSampleMessage
        {
            WorkPos = station,
            Type = type,
            Position = position,
            Score = score,
            BestPosition = BestPosition,
            BestScore = BestScore,
        });
    }

    private async Task SettleAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (SettleDelayMs > 0)
            await Task.Delay(SettleDelayMs, ct);
    }

    private async Task<double> ScoreAtAsync(ICamera camera)
    {
        using var image = await GrabGrayAsync(camera);
        return ComputeSharpness(image);
    }

    // ==================== 采集与评分 ====================

    private ICamera ResolveCamera()
    {
        if (string.IsNullOrWhiteSpace(CameraName))
            throw new InvalidOperationException("自动对焦节点：未选择相机");
        if (!_cameraMap.TryGetValue(CameraName, out var camera))
            throw new InvalidOperationException($"自动对焦节点：未找到相机 \"{CameraName}\"，可用：{string.Join(", ", _cameraMap.Keys)}");
        return camera;
    }

    /// <summary>采集一帧并转为单通道灰度 HImage</summary>
    private static async Task<HImage> GrabGrayAsync(ICamera camera)
    {
        var result = await camera.GrabFrameAsync();
        if (!result.IsSuccess)
            throw new InvalidOperationException($"自动对焦节点：{camera.GetType().GetDescription()} 采集失败 - {result.Message}");

        var (data, w, h, isMono) = result.Data;
        byte[] gray;
        if (isMono)
        {
            gray = data;
        }
        else
        {
            gray = new byte[w * h];
            var total = w * h;
            for (var i = 0; i < total; i++)
            {
                var src = i * 3;
                var b = data[src];
                var g = data[src + 1];
                var r = data[src + 2];
                gray[i] = (byte)((r * 76 + g * 150 + b * 30) >> 8); // 加权灰度
            }
        }

        unsafe
        {
            fixed (byte* ptr = gray)
            {
                return new HImage("byte", w, h, (IntPtr)ptr);
            }
        }
    }

    /// <summary>按方法计算 ROI 的清晰度分数</summary>
    private double ComputeSharpness(HImage grayImage)
    {
        using var roi = CropRoi(grayImage);

        if (Method == AutoFocusMethod.Variance)
        {
            using var domain = roi.GetDomain();
            roi.Intensity(domain, out double deviation);
            return deviation;
        }

        // Tenengrad：sobel 梯度幅值图像的灰度均值
        using var grad = roi.SobelAmp("sum_abs", 3);
        using var gradDomain = grad.GetDomain();
        return grad.Intensity(gradDomain, out double _);
    }

    /// <summary>按输入的 ROI 裁剪图像；未连接 ROI 时返回整幅图像副本</summary>
    private HImage CropRoi(HImage image)
    {
        if (Roi != null)
            return Roi.Crop(image);

        image.GetImageSize(out int width, out int height);
        return image.CropRectangle1(0, 0, height - 1, width - 1);
    }
}

/// <summary>清晰度评价方法</summary>
public enum AutoFocusMethod
{
    [Description("Tenengrad 梯度")]
    Tenengrad = 0,

    [Description("灰度偏差")]
    Variance = 1,
}

/// <summary>对焦轴下拉：只列相机相关轴（上相机 X/Y/Z、侧相机 Y）</summary>
public class FocusAxisItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        foreach (var axis in new[] { EAxis.CamUpX, EAxis.CamUpY, EAxis.CamUpZ, EAxis.CamSideY })
            items.Add(axis, axis.GetDescription());
        return items;
    }
}