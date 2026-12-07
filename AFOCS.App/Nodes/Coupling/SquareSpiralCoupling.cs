using AFOCS.App.Models;
using AFOCS.Infrastructure.Extensions;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Coupling;

/// <summary>
/// 回字找光（方形螺旋）路径生成器：以原点为中心，按「右 → 上 → 左 → 下」方向
/// 逐层向外扩展生成方螺旋采样格点，覆盖边长为 (2×maxCells+1) 的正方形区域。
/// 返回值为格点坐标（单位：步），实际脉冲坐标 = 格点坐标 × 步长。
/// </summary>
public static class SquareSpiralPath
{
    public static IReadOnlyList<(int X, int Y)> Build(int maxRadiusPulse, int stepPulse)
    {
        if (stepPulse <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepPulse), "步长必须大于 0");

        int maxCells = maxRadiusPulse / stepPulse;
        if (maxCells < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRadiusPulse), "扫描半径不能为负");

        var points = new List<(int X, int Y)> { (0, 0) };
        if (maxCells == 0)
            return points;

        // 方向：右(+X)、上(+Y)、左(-X)、下(-Y)
        int[] dx = { 1, 0, -1, 0 };
        int[] dy = { 0, 1, 0, -1 };

        int x = 0, y = 0, dir = 0;
        int legLen = 1;   // 当前边需要走的格点数
        int step = 0;     // 当前边已走的格点数
        int legs = 0;     // 已完成边数（每完成两条边，边长 +1）

        long maxPoints = (2L * maxCells + 1) * (2L * maxCells + 1);

        while (points.Count < maxPoints)
        {
            x += dx[dir];
            y += dy[dir];

            // 越过边界即表示已覆盖整个方形区域
            if (Math.Abs(x) > maxCells || Math.Abs(y) > maxCells)
                break;

            points.Add((x, y));

            if (++step == legLen)
            {
                step = 0;
                legs++;
                dir = (dir + 1) % 4;
                if (legs % 2 == 0)
                    legLen++;
            }
        }

        return points;
    }
}

/// <summary>回字找光可选的耦合直线 X/Y 轴（两轴须属于同一控制器）</summary>
public class CouplingXYAxisItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection();
        foreach (var axis in new[]
                 {
                     EAxis.CouplingLX, EAxis.CouplingLY,EAxis.CouplingLZ,
                     EAxis.CouplingRX, EAxis.CouplingRY,EAxis.CouplingRZ,
                 })
            items.Add(axis, axis.GetDescription());
        return items;
    }
}
