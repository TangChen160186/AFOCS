using System.ComponentModel;
using System.ComponentModel.Composition;
using System.IO;
using System.Text.Json.Serialization;
using System.Windows;
using AFOCS.App.Services;
using AFOCS.App.ViewModels;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.VisionEditor.Models;
using AFOCS.VisionEditor.Services;
using Caliburn.Micro;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Vision;

/// <summary>
/// 视觉检测节点：根据模板对新图进行视觉检测，输出 NCC 中心偏移、找边角度偏差、找点位置偏差。
/// 模板中已启用的流程若执行失败，整个节点报错；勾选「失败时手动干预」后，
/// 失败时会弹出窗口由操作员手动绘制测量线重新计算（跳过 NCC）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.VisionInspect", "视觉检测", "视觉")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "视觉检测", "视觉")]
[CategoryOrder("基础", 0), 
 CategoryOrder("配置", 1), 
 CategoryOrder("输入", 2),
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class VisionInspectNodeDefinition(
    ILogger logger,
    IEventAggregator eventAggregator,
    IWindowManager windowManager) : NodeDefinitionBase, IExecutableNode
{
    // ========== 输入端口 ==========

    /// <summary>输入图像（PixelData 灰度图，来自相机采集或图片文件节点）</summary>
    [JsonIgnore]
    [NodePort("Image", "图像", NodePortType.Object, true)]
    [Category("输入")]
    public PixelData? Image { get; set; }

    // ========== 输出端口 ==========
    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("NccDx", "NCC ΔX", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("NCC ΔX")]
    public double NccDx { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("NccDy", "NCC ΔY", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("NCC ΔY")]
    public double NccDy { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("NccX", "NCC中心X", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("NCC匹配中心X")]
    public double NccX { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("NccY", "NCC中心Y", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("NCC匹配中心Y")]
    public double NccY { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Edge1AngleDev", "边1角度偏差", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("边1角度偏差")]
    public double Edge1AngleDev { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Edge2AngleDev", "边2角度偏差", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("边2角度偏差")]
    public double Edge2AngleDev { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Edge1TemplateAngle", "边1模板角度", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("边1模板角度")]
    public double Edge1TemplateAngle { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Edge1FoundAngle", "边1新角度", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("边1新角度")]
    public double Edge1FoundAngle { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Edge2TemplateAngle", "边2模板角度", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("边2模板角度")]
    public double Edge2TemplateAngle { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Edge2FoundAngle", "边2新角度", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("边2新角度")]
    public double Edge2FoundAngle { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("PointDevX", "交点ΔX", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("交点ΔX")]
    public double PointDevX { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("PointDevY", "交点ΔY", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("交点ΔY")]
    public double PointDevY { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("PointX", "找点X", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("找点X")]
    public double PointX { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("PointY", "找点Y", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("找点Y")]
    public double PointY { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("CircleArea", "圆面积", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("圆面积")]
    public double CircleArea { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("CircleCenterX", "圆心X", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("圆心X")]
    public double CircleCenterX { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("CircleCenterY", "圆心Y", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("圆心Y")]
    public double CircleCenterY { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("CircleRadius", "圆半径", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("圆半径")]
    public double CircleRadius { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Roi", "匹配ROI", NodePortType.Object, false)]
    [Category("输出")]
    [DisplayName("匹配ROI")]
    public Roi? Roi { get; set; }

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Success", "检测成功", NodePortType.Bool, false)]
    [Category("输出")]
    [DisplayName("检测成功")]
    [Description("检测是否通过；失败且未勾选「失败时手动干预」时不再终止流程，而是输出 false，供条件判断节点分支")]
    public bool Success { get; set; } = true;

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Error", "错误信息", NodePortType.String, false)]
    [Category("输出")]
    [DisplayName("错误信息")]
    [Description("检测失败时的失败原因（NCC/找边/找点/找圆）；成功时为空字符串")]
    public string Error { get; set; } = string.Empty;

    // ========== 配置属性 ==========

    [DisplayName("模板路径")]
    [Editor(typeof(VtemplateFileEditor), typeof(VtemplateFileEditor))]
    [Category("配置")]
    public string TemplatePath
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    [DisplayName("相机")]
    [Description("检测结果绘制到该相机的监控面板；留空则自动跟随上游相机采集节点")]
    [ItemsSource(typeof(CameraCaptureNodeDefinition.CameraItemsSource))]
    [Category("配置")]
    public string CameraName
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    [DisplayName("失败时手动干预")]
    [Description("检测失败时弹出窗口，由操作员按失败边数手动绘制测量线并重新计算（跳过 NCC）；不勾选则失败直接抛异常终止流程")]
    [Category("配置")]
    public bool ManualIntervention
    {
        get;
        set => Set(ref field, value);
    } = false;

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        Success = true;
        Error = string.Empty;

        if (string.IsNullOrWhiteSpace(TemplatePath))
            throw new InvalidOperationException("视觉检测节点：模板路径为空，请先选择 .vtemplate 文件");
        if (!File.Exists(TemplatePath))
            throw new InvalidOperationException($"视觉检测节点：模板文件不存在 \"{TemplatePath}\"");

        var pixelData = Image;
        if (pixelData == null || pixelData.Data.Length == 0)
            throw new InvalidOperationException("视觉检测节点：输入图像为空，请连接相机节点");

        var json = await File.ReadAllTextAsync(TemplatePath);
        var template = JsonHelper.Deserialize<VisionTemplate>(json);
        if (template == null)
            throw new InvalidOperationException($"视觉检测节点：模板解析失败 \"{TemplatePath}\"");

        // PixelData → HImage → 执行检测
        VisionInspectionResult result;
        try
        {
            using var hImage = pixelData.ToHImage();
            var service = new VisionInspectionService();
            result = service.Inspect(hImage, template)
                ?? throw new InvalidOperationException("视觉检测节点：Inspect 返回 null");
        }
        catch (Exception ex)
        {
            logger.Error(ex, "视觉检测执行失败");
            throw;
        }

        var errors = CollectErrors(template, result, includeNcc: true);
        if (errors.Count > 0)
        {
            if (!ManualIntervention)
            {
                // 未勾选「失败时手动干预」：不再抛异常终止流程，而是标记失败并输出结果，
                // 供下游条件判断节点按 Success 决定走自动对焦还是其它分支。
                Success = false;
                Error = string.Join("；", errors);
                logger.Warning("视觉检测失败（未手动干预），输出失败结果：{Errors}", Error);

                FillOutputs(result, template);
                PublishInspectionResult(context, result, template);
                return BuildReturn(result, template, Success, Error);
            }

            logger.Warning("视觉检测失败，进入手动干预：{Errors}", string.Join("；", errors));

            var drawnMap = await ManualInterventionAsync(context, pixelData, template, result);
            if (drawnMap == null)
                throw new InvalidOperationException("视觉检测节点：手动干预已取消");

            result = RecomputeWithDrawnLines(template, result, drawnMap);

            var remaining = CollectErrors(template, result, includeNcc: false);
            if (remaining.Count > 0)
                throw new InvalidOperationException("视觉检测节点（手动干预后仍失败）：" + string.Join("；", remaining));
        }

        FillOutputs(result, template);

        logger.Information($"视觉检测完成,结果: NccDx={result.Dx}, NccDy={result.Dy}, NccX={result.NccResultColumn}, NccY={result.NccResultRow}, Edge1AngleDev={result.Edge1AngleDev}, Edge2AngleDev={result.Edge2AngleDev}, PointDevX={result.PointDevX}, PointDevY={result.PointDevY}, PointX={result.PointResultX}, PointY={result.PointResultY}, CircleArea={result.CircleResultArea}, CircleCenterX={result.CircleResultX}, CircleCenterY={result.CircleResultY}, CircleRadius={result.CircleResultRadius}");

        PublishInspectionResult(context, result, template);

        return BuildReturn(result, template, Success, Error);
    }

    // ========== 手动干预 ==========

    /// <summary>
    /// 弹出手动干预窗口：左侧列出所有检测失败项（找边可编辑，NCC/找点仅提示）。
    /// 返回 边序号 → 编辑后的测量线；操作员取消返回 null。
    /// </summary>
    private async Task<Dictionary<int, DrawnEdgeLine>?> ManualInterventionAsync(
        Dictionary<string, object?> context, PixelData pixelData,
        VisionTemplate template, VisionInspectionResult result)
    {
        // 构建失败项列表：可编辑的找边项 + 仅提示的 NCC/找点项
        var items = new List<ManualInspectItem>();
        if (template.Ncc.IsEnabled && !result.NccSuccess)
            items.Add(new ManualInspectItem
            {
                Key = "Ncc",
                DisplayName = "NCC 模板匹配",
                Editable = false,
                FailReason = "匹配失败（手动干预将跳过 NCC）",
            });

        bool needEdge1 = template.EdgeFind1.IsEnabled && !result.Edge1Success;
        bool needEdge2 = template.EdgeFind2.IsEnabled && !result.Edge2Success;
        // 找点失败但两边都成功：需要重画两边以重算交点
        if (template.PointFind.IsEnabled && !result.PointSuccess && result.Edge1Success && result.Edge2Success)
        {
            needEdge1 = template.EdgeFind1.IsEnabled;
            needEdge2 = template.EdgeFind2.IsEnabled;
        }

        if (needEdge1)
            items.Add(new ManualInspectItem
            {
                Key = "Edge1",
                DisplayName = "找边 1",
                Editable = true,
                FailReason = "请在右侧编辑测量线",
                Row1 = template.EdgeFind1.Row1, Col1 = template.EdgeFind1.Col1,
                Row2 = template.EdgeFind1.Row2, Col2 = template.EdgeFind1.Col2,
            });
        if (needEdge2)
            items.Add(new ManualInspectItem
            {
                Key = "Edge2",
                DisplayName = "找边 2",
                Editable = true,
                FailReason = "请在右侧编辑测量线",
                Row1 = template.EdgeFind2.Row1, Col1 = template.EdgeFind2.Col1,
                Row2 = template.EdgeFind2.Row2, Col2 = template.EdgeFind2.Col2,
            });

        if (template.PointFind.IsEnabled && !result.PointSuccess)
            items.Add(new ManualInspectItem
            {
                Key = "Point",
                DisplayName = "找点",
                Editable = false,
                FailReason = "交点未找到（编辑边后自动重算）",
            });

        if (!items.Any(i => i.Editable))
            throw new InvalidOperationException("视觉检测节点：检测失败但没有可手动干预的边，无法自动恢复");

        // 打开当前工位总览窗口作为弹窗宿主（失败不影响干预流程）
        Window? owner = null;
        try
        {
            var workPos = context.TryGetValue(FlowExecutor.WorkPosKey, out var wp) && wp is WorkPos pos
                ? pos
                : default;
            owner = workPos switch
            {
                WorkPos.Left => await Commands.ViewLeftStationOverviewCommandHandler.EnsureWindowAsync(),
                WorkPos.Right => await Commands.ViewRightStationOverviewCommandHandler.EnsureWindowAsync(),
                _ => null,
            };
        }
        catch (Exception ex)
        {
            logger.Warning(ex, "打开总览窗口失败，手动干预将使用独立窗口");
        }

        var dialog = IoC.Get<ManualInspectDialogViewModel>();
        dialog.Image = pixelData;
        dialog.Items = items;

        // 模态窗口的 Owner 必须在显示前设置，因此手动创建窗口而非 WindowManager.ShowDialogAsync
        var view = ViewLocator.LocateForModel(dialog, null, null);
        if (view is Window window)
        {
            ViewModelBinder.Bind(dialog, view, null);
            if (owner != null)
            {
                window.Owner = owner;
                window.Topmost = true;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            window.ShowDialog();
        }
        else
        {
            await windowManager.ShowDialogAsync(dialog);
        }

        if (dialog.Cancelled)
            return null;

        var drawnMap = new Dictionary<int, DrawnEdgeLine>();
        foreach (var item in items)
        {
            if (!item.Editable)
                continue;
            if (item.Key == "Edge1")
                drawnMap[1] = item.ToDrawnLine();
            else if (item.Key == "Edge2")
                drawnMap[2] = item.ToDrawnLine();
        }
        return drawnMap;
    }

    /// <summary>直接用画线（或模板线）坐标重新计算找边角度与找点</summary>
    private VisionInspectionResult RecomputeWithDrawnLines(
        VisionTemplate template,
        VisionInspectionResult result, Dictionary<int, DrawnEdgeLine> drawnMap)
    {
        var svc = new VisionInspectionService();

        // 找边1：直接用画线坐标计算角度偏差
        if (template.EdgeFind1.IsEnabled)
        {
            var (r1, c1, r2, c2) = GetEdgeLine(drawnMap, 1, template.EdgeFind1);
            bool ok = svc.ComputeEdgeFromLine(template.EdgeFind1,
                r1, c1, r2, c2,
                out var dev, out var angle,
                out var sx, out var sy, out var ex, out var ey);
            result.Edge1Success = ok;
            result.Edge1AngleDev = dev;
            result.Edge1Angle = angle;
            result.Edge1ResultStartX = sx;
            result.Edge1ResultStartY = sy;
            result.Edge1ResultEndX = ex;
            result.Edge1ResultEndY = ey;
        }

        // 找边2
        if (template.EdgeFind2.IsEnabled)
        {
            var (r1, c1, r2, c2) = GetEdgeLine(drawnMap, 2, template.EdgeFind2);
            bool ok = svc.ComputeEdgeFromLine(template.EdgeFind2,
                r1, c1, r2, c2,
                out var dev, out var angle,
                out var sx, out var sy, out var ex, out var ey);
            result.Edge2Success = ok;
            result.Edge2AngleDev = dev;
            result.Edge2Angle = angle;
            result.Edge2ResultStartX = sx;
            result.Edge2ResultStartY = sy;
            result.Edge2ResultEndX = ex;
            result.Edge2ResultEndY = ey;
        }

        // 找点（用两条边的线段求交点）
        if (template.PointFind.IsEnabled)
        {
            if (result.Edge1Success && result.Edge2Success)
            {
                bool ok = svc.InspectPointFromEdges(
                    result.Edge1ResultStartX, result.Edge1ResultStartY, result.Edge1ResultEndX, result.Edge1ResultEndY,
                    result.Edge2ResultStartX, result.Edge2ResultStartY, result.Edge2ResultEndX, result.Edge2ResultEndY,
                    template.PointFind.ResultX, template.PointFind.ResultY,
                    out var devX, out var devY, out var px, out var py);
                result.PointSuccess = ok;
                result.PointDevX = devX;
                result.PointDevY = devY;
                result.PointResultX = px;
                result.PointResultY = py;
            }
            else
            {
                result.PointSuccess = false;
            }
        }

        return result;
    }

    /// <summary>取某条边的测量线：优先用户画线，否则回退模板线（无 NCC 补偿）</summary>
    private static (double R1, double C1, double R2, double C2) GetEdgeLine(
        Dictionary<int, DrawnEdgeLine> drawnMap, int edge, EdgeFindConfig cfg)
    {
        if (drawnMap.TryGetValue(edge, out var line))
            return (line.Row1, line.Col1, line.Row2, line.Col2);
        return (cfg.Row1, cfg.Col1, cfg.Row2, cfg.Col2);
    }

    // ========== 工具方法 ==========

    private static List<string> CollectErrors(
        VisionTemplate template, VisionInspectionResult result, bool includeNcc)
    {
        var errors = new List<string>(4);
        if (includeNcc && template.Ncc.IsEnabled && !result.NccSuccess) errors.Add("NCC 模板匹配失败");
        if (template.EdgeFind1.IsEnabled && !result.Edge1Success) errors.Add("找边1 失败");
        if (template.EdgeFind2.IsEnabled && !result.Edge2Success) errors.Add("找边2 失败");
        if (template.PointFind.IsEnabled && !result.PointSuccess) errors.Add("找点 失败");
        if (template.CircleFind.IsEnabled && !result.CircleSuccess) errors.Add("找圆 失败");
        return errors;
    }

    /// <summary>把检测结果填充到节点输出属性（普通检测与手动干预共用）</summary>
    private void FillOutputs(VisionInspectionResult result, VisionTemplate template)
    {
        NccDx = result.Dx;
        NccDy = result.Dy;
        NccX = result.NccResultColumn;
        NccY = result.NccResultRow;
        Edge1AngleDev = result.Edge1AngleDev;
        Edge2AngleDev = result.Edge2AngleDev;
        Edge1TemplateAngle = template.EdgeFind1.ResultAngleDeg;
        Edge1FoundAngle = result.Edge1Angle;
        Edge2TemplateAngle = template.EdgeFind2.ResultAngleDeg;
        Edge2FoundAngle = result.Edge2Angle;
        PointDevX = result.PointDevX;
        PointDevY = result.PointDevY;
        PointX = result.PointResultX;
        PointY = result.PointResultY;
        CircleArea = result.CircleResultArea;
        CircleCenterX = result.CircleResultX;
        CircleCenterY = result.CircleResultY;
        CircleRadius = result.CircleResultRadius;
        Roi = ResolveRoi(result, template);
    }

    /// <summary>
    /// 计算匹配 ROI 输出：NCC 成功时用匹配结果外接框；失败（NccRoi 为 null）时
    /// 回退到模板文件里配置的 NCC 模板 ROI（RECTANGLE2 的轴对齐外接框）。
    /// </summary>
    private static Roi ResolveRoi(VisionInspectionResult result, VisionTemplate template)
        => result.NccRoi
            ?? Roi.FromRectangle2(
                template.Ncc.Row, template.Ncc.Column,
                template.Ncc.Phi, template.Ncc.Length1, template.Ncc.Length2);

    /// <summary>构建节点返回字典（普通检测与手动干预共用）</summary>
    private static Dictionary<string, object?> BuildReturn(
        VisionInspectionResult result, VisionTemplate template, bool success, string error)
        => new()
        {
            ["Success"] = success,
            ["Error"] = error,
            ["NccDx"] = result.Dx,
            ["NccDy"] = result.Dy,
            ["NccX"] = result.NccResultColumn,
            ["NccY"] = result.NccResultRow,
            ["Edge1AngleDev"] = result.Edge1AngleDev,
            ["Edge2AngleDev"] = result.Edge2AngleDev,
            ["Edge1TemplateAngle"] = template.EdgeFind1.ResultAngleDeg,
            ["Edge1FoundAngle"] = result.Edge1Angle,
            ["Edge2TemplateAngle"] = template.EdgeFind2.ResultAngleDeg,
            ["Edge2FoundAngle"] = result.Edge2Angle,
            ["PointDevX"] = result.PointDevX,
            ["PointDevY"] = result.PointDevY,
            ["PointX"] = result.PointResultX,
            ["PointY"] = result.PointResultY,
            ["CircleArea"] = result.CircleResultArea,
            ["CircleCenterX"] = result.CircleResultX,
            ["CircleCenterY"] = result.CircleResultY,
            ["CircleRadius"] = result.CircleResultRadius,
            ["Roi"] = ResolveRoi(result, template),
        };

    /// <summary>
    /// 发布视觉检测结果消息，供对应相机的监控面板叠加绘制。
    /// 相机名解析优先级：节点配置的相机 > 上游相机采集节点写入上下文的相机。
    /// </summary>
    private void PublishInspectionResult(
        Dictionary<string, object?> context, VisionInspectionResult result, VisionTemplate template)
    {
        var cameraName = CameraName;
        if (string.IsNullOrWhiteSpace(cameraName)
            && context.TryGetValue("CameraName", out var ctxCamera) && ctxCamera is string s)
        {
            cameraName = s;
        }

        if (string.IsNullOrWhiteSpace(cameraName))
            return;

        var workPos = context.TryGetValue(FlowExecutor.WorkPosKey, out var wp) && wp is WorkPos pos
            ? pos
            : default;

        _ = eventAggregator.PublishOnUIThreadAsync(new VisionInspectionMessage
        {
            CameraName = cameraName,
            WorkPos = workPos,
            Result = result,
            ModelPath = template.Ncc.ModelPath ?? string.Empty,
        });
    }
}
