using System.IO;
using AFOCS.VisionEditor.Models;
using HalconDotNet;

namespace AFOCS.VisionEditor.Services;

/// <summary>
/// 视觉检测服务：传入 HImage，基于模板结果计算各流程的偏差量。
/// 流程：NCC(计算偏移dx,dy) → 偏移后的找边1/2(角度偏差) → 找点(点偏差)
/// NCC 使用 Halcon ReadShapeModel/FindShapeModel，找边使用 Halcon HMetrologyModel。
/// </summary>
public class VisionInspectionService
{
    /// <summary>
    /// 对新图像执行检测，返回各流程的偏差结果。
    /// </summary>
    /// <param name="hImage">Halcon 图像</param>
    /// <param name="template">已通过 VisionExecutionService 执行过模板计算的 VisionTemplate</param>
    public VisionInspectionResult? Inspect(HImage hImage, VisionTemplate template)
    {
        if (hImage == null)
            return null;

        var result = new VisionInspectionResult();
        double dx = 0, dy = 0;

        // Step 1: NCC → 计算匹配偏移
        if (template.Ncc.IsEnabled)
        {
            result.NccSuccess = ExecuteNccInspectionHalcon(
                hImage, template.Ncc,
                out dx, out dy, out var matchedAngle,
                out var newCx, out var newCy);
            result.Dx = dx;
            result.Dy = dy;
            result.NccResultColumn = newCx;
            result.NccResultRow = newCy;
            result.NccResultAngle = matchedAngle;

            if (result.NccSuccess)
            {
                result.NccRoi = Roi.FromRectangle2(
                    newCy, newCx,
                    matchedAngle * Math.PI / 180.0,
                    template.Ncc.Length1, template.Ncc.Length2);
            }
        }

        double e1StartX = 0, e1StartY = 0, e1EndX = 0, e1EndY = 0;
        double e2StartX = 0, e2StartY = 0, e2EndX = 0, e2EndY = 0;

        // Step 2: 找边1（Halcon HMetrologyModel，ROI 用 NCC 偏移补偿）
        if (template.EdgeFind1.IsEnabled)
        {
            result.Edge1Success = ExecuteEdgeInspectionHalcon(
                hImage, template.EdgeFind1, dx, dy,
                out var edge1Dev, out var edge1Angle,
                out e1StartX, out e1StartY,
                out e1EndX, out e1EndY);
            result.Edge1AngleDev = edge1Dev;
            result.Edge1Angle = edge1Angle;
            result.Edge1ResultStartX = e1StartX;
            result.Edge1ResultStartY = e1StartY;
            result.Edge1ResultEndX = e1EndX;
            result.Edge1ResultEndY = e1EndY;
        }

        // Step 3: 找边2
        if (template.EdgeFind2.IsEnabled)
        {
            result.Edge2Success = ExecuteEdgeInspectionHalcon(
                hImage, template.EdgeFind2, dx, dy,
                out var edge2Dev, out var edge2Angle,
                out e2StartX, out e2StartY,
                out e2EndX, out e2EndY);
            result.Edge2AngleDev = edge2Dev;
            result.Edge2Angle = edge2Angle;
            result.Edge2ResultStartX = e2StartX;
            result.Edge2ResultStartY = e2StartY;
            result.Edge2ResultEndX = e2EndX;
            result.Edge2ResultEndY = e2EndY;
        }

        // Step 4: 找点（即使某条边失败也进入分支并明确标记失败，保证所有失败项都被收集）
        if (template.PointFind.IsEnabled)
        {
            if (result.Edge1Success && result.Edge2Success)
            {
                result.PointSuccess = ExecutePointInspection(
                    e1StartX, e1StartY, e1EndX, e1EndY,
                    e2StartX, e2StartY, e2EndX, e2EndY,
                    template.PointFind.ResultX, template.PointFind.ResultY,
                    out var devX, out var devY,
                    out var newPx, out var newPy);
                result.PointDevX = devX;
                result.PointDevY = devY;
                result.PointResultX = newPx;
                result.PointResultY = newPy;
            }
            else
            {
                result.PointSuccess = false;
            }
        }

        // Step 5: 找圆（阈值分割 + 连通域 + 圆度/面积筛选，输出圆心、半径、面积与覆盖质量指标）
        if (template.CircleFind.IsEnabled)
        {
            result.CircleSuccess = ExecuteCircleInspectionHalcon(
                hImage, template.CircleFind,
                out var circleX, out var circleY, out var circleRadius, out var circleArea,
                out var circleCircularity, out var circleCoverage);
            result.CircleResultX = circleX;
            result.CircleResultY = circleY;
            result.CircleResultRadius = circleRadius;
            result.CircleResultArea = circleArea;
            result.CircleResultCircularity = circleCircularity;
            result.CircleResultCoverage = circleCoverage;
        }

        return result;
    }

    // ==================== NCC：Halcon ReadShapeModel/FindShapeModel ====================

    private static bool ExecuteNccInspectionHalcon(
        HImage hImage, NccConfig cfg,
        out double dx, out double dy, out double matchedAngle,
        out double newCx, out double newCy)
    {
        dx = dy = 0;
        matchedAngle = 0;
        newCx = newCy = 0;
        try
        {
            if (string.IsNullOrEmpty(cfg.ModelPath) || !File.Exists(cfg.ModelPath))
                return false;

            HOperatorSet.ReadShapeModel(cfg.ModelPath, out HTuple modelId);

            HOperatorSet.FindShapeModel(hImage, modelId,
                new HTuple(0).TupleRad(), new HTuple(360).TupleRad(),
                cfg.MinScore, 1, 0.5, "least_squares",
                new HTuple(4).TupleConcat(1), 0.4,
                out HTuple hvRow, out HTuple hvColumn, out HTuple hvAngle, out HTuple hvScore);

            if (hvScore.Length > 0 && hvScore[0].D > 0)
            {
                newCx = hvColumn[0].D;
                newCy = hvRow[0].D;
                matchedAngle = hvAngle[0].D * 180.0 / Math.PI;
                dx = newCx - cfg.ResultX;
                dy = newCy - cfg.ResultY;
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    // ==================== 找边 ====================

    private static bool ExecuteEdgeInspectionHalcon(
        HImage hImage, EdgeFindConfig cfg, double dx, double dy,
        out double angleDev, out double foundAngle,
        out double startX, out double startY,
        out double endX, out double endY)
        => ExecuteEdgeLine(
            hImage, cfg,
            cfg.Row1 + dy, cfg.Col1 + dx, cfg.Row2 + dy, cfg.Col2 + dx,
            out angleDev, out foundAngle,
            out startX, out startY, out endX, out endY);

    /// <summary>
    /// 直接用人工绘制的线段计算角度偏差（手动干预模式，不跑 Halcon 计量模型）。
    /// 结果边即画线本身。
    /// </summary>
    public bool ComputeEdgeFromLine(
        EdgeFindConfig cfg,
        double row1, double col1, double row2, double col2,
        out double angleDev, out double foundAngle,
        out double startX, out double startY,
        out double endX, out double endY)
    {
        startX = col1;
        startY = row1;
        endX = col2;
        endY = row2;

        try
        {
            HOperatorSet.AngleLx(endY, endX, startY, startX, out HTuple angle);
            foundAngle = angle[0].D * 180.0 / Math.PI;
            angleDev = NormalizeAngle(foundAngle - cfg.ResultAngleDeg);
            return true;
        }
        catch
        {
            foundAngle = 0;
            angleDev = 0;
            return false;
        }
    }

    /// <summary>找边核心：以给定测量线执行 Halcon 计量模型，返回结果线段与角度偏差</summary>
    private static bool ExecuteEdgeLine(
        HImage hImage, EdgeFindConfig cfg,
        double r1, double c1, double r2, double c2,
        out double angleDev, out double foundAngle,
        out double startX, out double startY,
        out double endX, out double endY)
    {
        angleDev = 0;
        foundAngle = 0;
        startX = startY = endX = endY = 0;
        try
        {
            hImage.GetImageSize(out int width, out int height);

            using var metrologyModel = new HMetrologyModel();
            metrologyModel.SetMetrologyModelImageSize(width, height);

            metrologyModel.AddMetrologyObjectLineMeasure(
                r1, c1, r2, c2,
                cfg.MeasureLength1, cfg.MeasureLength2,
                cfg.MeasureSigma, cfg.MeasureThreshold,
                new HTuple(), new HTuple());

            metrologyModel.ApplyMetrologyModel(hImage);

            HTuple lineRet = metrologyModel.GetMetrologyObjectResult(
                "all", "all", "result_type", "all_param");

            double[] retAry = lineRet.DArr;
            if (retAry.Length < 4) return false;

            startX = retAry[1];
            startY = retAry[0];
            endX = retAry[3];
            endY = retAry[2];

            HOperatorSet.AngleLx(endY, endX, startY, startX, out HTuple angle);
            double newAngle = angle[0].D * 180.0 / Math.PI;
            foundAngle = newAngle;
            angleDev = NormalizeAngle(newAngle - cfg.ResultAngleDeg);

            return true;
        }
        catch
        {
            return false;
        }
    }

    // ==================== 找点 ====================

    /// <summary>用两条边结果计算交点（失败手动干预模式复用）</summary>
    public bool InspectPointFromEdges(
        double e1StartX, double e1StartY, double e1EndX, double e1EndY,
        double e2StartX, double e2StartY, double e2EndX, double e2EndY,
        double templatePointX, double templatePointY,
        out double devX, out double devY,
        out double newPx, out double newPy)
        => ExecutePointInspection(
            e1StartX, e1StartY, e1EndX, e1EndY,
            e2StartX, e2StartY, e2EndX, e2EndY,
            templatePointX, templatePointY,
            out devX, out devY,
            out newPx, out newPy);

    private static bool ExecutePointInspection(
        double e1StartX, double e1StartY, double e1EndX, double e1EndY,
        double e2StartX, double e2StartY, double e2EndX, double e2EndY,
        double templatePointX, double templatePointY,
        out double devX, out double devY,
        out double newPx, out double newPy)
    {
        devX = devY = 0;
        newPx = newPy = 0;
        try
        {
            if (!LineIntersection(
                    e1StartX, e1StartY, e1EndX, e1EndY,
                    e2StartX, e2StartY, e2EndX, e2EndY,
                    out newPx, out newPy))
                return false;

            devX = newPx - templatePointX;
            devY = newPy - templatePointY;
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ==================== 找圆（面积） ====================

    /// <summary>
    /// 找圆检测：threshold 提取暗区域 → connection 连通域 → select_shape 按圆度与面积筛选
    /// → 取面积最大的区域 → area_center / smallest_circle 得到圆心、半径与像素面积，
    /// 并计算圆度（circularity）与覆盖率（面积/外接圆面积）两个覆盖质量指标。
    /// </summary>
    private static bool ExecuteCircleInspectionHalcon(
        HImage hImage, CircleFindConfig cfg,
        out double centerX, out double centerY, out double radius, out double area,
        out double circularity, out double coverage)
    {
        centerX = centerY = radius = area = circularity = coverage = 0;
        try
        {
            // 1. 阈值分割：提取暗区域（黑色圈）
            HOperatorSet.Threshold(hImage, out HObject darkRegion, cfg.MinGray, cfg.MaxGray);

            // 2. 连通域
            HOperatorSet.Connection(darkRegion, out HObject connected);

            // 3. 按圆度 + 面积筛选
            HOperatorSet.SelectShape(connected, out HObject byCircularity,
                "circularity", "and", cfg.MinCircularity, 1.0);
            HOperatorSet.SelectShape(byCircularity, out HObject selected,
                "area", "and", cfg.MinArea, cfg.MaxArea);

            // 4. 取面积最大的候选圆
            HOperatorSet.AreaCenter(selected, out HTuple areas, out HTuple rows, out HTuple cols);
            if (areas.Length == 0)
                return false;

            int maxIdx = 0;
            double maxArea = areas[0].D;
            for (int i = 1; i < areas.Length; i++)
            {
                if (areas[i].D > maxArea)
                {
                    maxArea = areas[i].D;
                    maxIdx = i;
                }
            }

            // 5. 最小外接圆得到圆心与半径
            HOperatorSet.SmallestCircle(selected, out HTuple sRows, out HTuple sCols, out HTuple sRadii);

            centerX = sCols[maxIdx].D;
            centerY = sRows[maxIdx].D;
            radius = sRadii[maxIdx].D;
            area = areas[maxIdx].D;

            // 6. 圆度 + 覆盖率（覆盖质量指标）
            HOperatorSet.Circularity(selected, out HTuple circularities);
            circularity = circularities[maxIdx].D;

            double circleArea = Math.PI * radius * radius;
            coverage = circleArea > 0 ? area / circleArea : 0;

            return true;
        }
        catch
        {
            return false;
        }
    }

    // ==================== 工具方法 ====================

    private static double NormalizeAngle(double deg)
    {
        deg %= 360;
        if (deg > 180) deg -= 360;
        if (deg < -180) deg += 360;
        return deg;
    }

    private static bool LineIntersection(
        double x1, double y1, double x2, double y2,
        double x3, double y3, double x4, double y4,
        out double ix, out double iy)
    {
        ix = iy = 0;
        double denom = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
        if (Math.Abs(denom) < 1e-10) return false;
        double t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / denom;
        ix = x1 + t * (x2 - x1);
        iy = y1 + t * (y2 - y1);
        return true;
    }
}

/// <summary>
/// 视觉检测偏差结果。各字段仅在对应流程启用且成功时有效。
/// </summary>
public class VisionInspectionResult
{
    public bool NccSuccess { get; set; }
    public double Dx { get; set; }
    public double Dy { get; set; }

    /// <summary>NCC 匹配到的模板外接矩形 ROI（成功时有效），供下游节点复用</summary>
    public Roi? NccRoi { get; set; }

    // NCC 绘制用：匹配到的位置
    public double NccResultRow { get; set; }
    public double NccResultColumn { get; set; }
    public double NccResultAngle { get; set; }

    public bool Edge1Success { get; set; }
    public double Edge1AngleDev { get; set; }
    // 找边1 新找到的角度（度）
    public double Edge1Angle { get; set; }
    // 找边1 绘制用：结果线段端点
    public double Edge1ResultStartX { get; set; }
    public double Edge1ResultStartY { get; set; }
    public double Edge1ResultEndX { get; set; }
    public double Edge1ResultEndY { get; set; }

    public bool Edge2Success { get; set; }
    public double Edge2AngleDev { get; set; }
    // 找边2 新找到的角度（度）
    public double Edge2Angle { get; set; }
    // 找边2 绘制用：结果线段端点
    public double Edge2ResultStartX { get; set; }
    public double Edge2ResultStartY { get; set; }
    public double Edge2ResultEndX { get; set; }
    public double Edge2ResultEndY { get; set; }

    public bool PointSuccess { get; set; }
    public double PointDevX { get; set; }
    public double PointDevY { get; set; }
    // 找点 绘制用：新交点坐标
    public double PointResultX { get; set; }
    public double PointResultY { get; set; }

    public bool CircleSuccess { get; set; }
    // 找圆 圆心坐标（像素）
    public double CircleResultX { get; set; }
    public double CircleResultY { get; set; }
    // 找圆 最小外接圆半径（像素）
    public double CircleResultRadius { get; set; }
    // 找圆 区域实际像素面积
    public double CircleResultArea { get; set; }
    // 找圆 圆度（0~1，越接近 1 越接近正圆）
    public double CircleResultCircularity { get; set; }
    // 找圆 覆盖率（区域面积/最小外接圆面积，0~1，体现覆盖完整性）
    public double CircleResultCoverage { get; set; }
}
