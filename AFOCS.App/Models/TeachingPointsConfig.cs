using AFOCS.Infrastructure;

namespace AFOCS.App.Models;
// ==================== JSON 持久化 POCO ====================

public class TeachingPointsConfig
{
    public List<TeachingPointPoco> Points { get; set; } = [];
}

/// <summary>
/// 示教点：<b>一个名字 + 一套轴</b>，左/右工位各自保存坐标值。
/// <para>
/// 轴集合左右共用（同一套轴角色，界面只勾选一次），只有坐标分左右；
/// 节点运行时按<b>流程工位</b>（<c>context["WorkPos"]</c>）取对应工位的坐标，
/// 因此同一份流程在左/右工位执行时自动使用各自的示教坐标。
/// </para>
/// </summary>
public class TeachingPointPoco
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>示教点名称（左右工位共用，只需命名一次）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>该示教点包含的轴（顺序即界面显示顺序；左右工位共用）</summary>
    public List<EAxis> AxisKeys { get; set; } = [];

    /// <summary>左工位各轴坐标（稀疏存储：只保存已示教的轴）</summary>
    public Dictionary<EAxis, double> LeftPositions { get; set; } = [];

    /// <summary>右工位各轴坐标（稀疏存储：只保存已示教的轴）</summary>
    public Dictionary<EAxis, double> RightPositions { get; set; } = [];

    /// <summary>取指定工位的坐标字典（0 / 未指定时回退为左工位）</summary>
    public Dictionary<EAxis, double> GetPositions(WorkPos station)
        => station == WorkPos.Right ? RightPositions : LeftPositions;

    /// <summary>
    /// 取出该工位尚未示教（缺坐标）的轴。
    /// 运行前据此报错，避免未示教的轴被当作 0 而生静默运动到 0 位。
    /// </summary>
    public List<EAxis> GetMissingAxes(WorkPos station)
    {
        var positions = GetPositions(station);
        return AxisKeys.Where(k => !positions.ContainsKey(k)).ToList();
    }
}