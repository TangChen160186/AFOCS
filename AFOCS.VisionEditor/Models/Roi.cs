using HalconDotNet;

namespace AFOCS.VisionEditor.Models;

/// <summary>
/// 轴对齐矩形 ROI（像素坐标，Row 为行/纵向，Column 为列/横向）。
/// 作为节点间传递的感兴趣区域对象：视觉节点输出模板匹配区域，下游节点（如自动对焦）据此裁剪评分。
/// </summary>
public class Roi
{
    /// <summary>左上角行（含）</summary>
    public double Row1 { get; set; }

    /// <summary>左上角列（含）</summary>
    public double Col1 { get; set; }

    /// <summary>右下角行（含）</summary>
    public double Row2 { get; set; }

    /// <summary>右下角列（含）</summary>
    public double Col2 { get; set; }

    public Roi() { }

    public Roi(double row1, double col1, double row2, double col2)
    {
        Row1 = row1;
        Col1 = col1;
        Row2 = row2;
        Col2 = col2;
    }

    public double Width => Math.Max(0, Col2 - Col1 + 1);
    public double Height => Math.Max(0, Row2 - Row1 + 1);

    /// <summary>
    /// 裁剪图像；坐标越界时自动钳制到图像范围内，无效 ROI 回退整幅图像副本。
    /// </summary>
    public HImage Crop(HImage image)
    {
        image.GetImageSize(out int width, out int height);

        var col1 = (int)Math.Clamp(Math.Min(Col1, Col2), 0, width - 1);
        var row1 = (int)Math.Clamp(Math.Min(Row1, Row2), 0, height - 1);
        var col2 = (int)Math.Clamp(Math.Max(Col1, Col2), 0, width - 1);
        var row2 = (int)Math.Clamp(Math.Max(Row1, Row2), 0, height - 1);

        if (row2 < row1 || col2 < col1)
            return image.CropRectangle1(0, 0, height - 1, width - 1);

        return image.CropRectangle1(row1, col1, row2, col2);
    }

    /// <summary>
    /// 由 Halcon 旋转矩形（RECTANGLE2：中心 row/column、角度 phi（弧度）、半长 length1、半宽 length2）
    /// 计算其轴对齐外接矩形 ROI。
    /// </summary>
    public static Roi FromRectangle2(double row, double column, double phi, double length1, double length2)
    {
        var cos = Math.Cos(phi);
        var sin = Math.Sin(phi);

        var minRow = double.MaxValue;
        var maxRow = double.MinValue;
        var minCol = double.MaxValue;
        var maxCol = double.MinValue;

        foreach (var (s1, s2) in new[] { (1.0, 1.0), (1.0, -1.0), (-1.0, 1.0), (-1.0, -1.0) })
        {
            var l1 = s1 * length1;
            var l2 = s2 * length2;
            var c = column + l1 * cos - l2 * sin;
            var r = row + l1 * sin + l2 * cos;

            minRow = Math.Min(minRow, r);
            maxRow = Math.Max(maxRow, r);
            minCol = Math.Min(minCol, c);
            maxCol = Math.Max(maxCol, c);
        }

        return new Roi(minRow, minCol, maxRow, maxCol);
    }
}
