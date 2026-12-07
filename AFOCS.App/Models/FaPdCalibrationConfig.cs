using AFOCS.Infrastructure;

namespace AFOCS.App.Models;

/// <summary>
/// 单个工位的 FA 下表面到 PD 测高标定值。
/// <para>
/// 计算逻辑：
///   H_total = (P1 - P0) + H_pd
///   Δd      = (Y1 - Y0) × Precision
///   H_final = H_total - Δd - H0
/// 其中 P0/H0/Y0 为标定值，P1/H_pd/Y1 为运行时值。
/// </para>
/// </summary>
public class FaPdCalibrationStationConfig
{
    /// <summary>该工位是否已完成标定</summary>
    public bool IsCalibrated { get; set; }

    /// <summary>该工位的测高方向轴</summary>
    public EAxis Axis { get; set; } = EAxis.CouplingLZ;

    /// <summary>标定示教点的轴位置 P0</summary>
    public double AxisPosition { get; set; }

    /// <summary>标定测高值 H0</summary>
    public double HeightValue { get; set; }

    /// <summary>标定视觉找点像素 X（Y0.x）</summary>
    public double PixelX { get; set; }

    /// <summary>标定视觉找点像素 Y（Y0.y）</summary>
    public double PixelY { get; set; }

    /// <summary>该工位所用相机的精度 (mm/pixel)</summary>
    public double Precision { get; set; }

    /// <summary>标定使用的相机名</summary>
    public string CameraName { get; set; } = string.Empty;

    /// <summary>视觉模板路径</summary>
    public string TemplatePath { get; set; } = string.Empty;

    /// <summary>标定使用的测高仪通道（1~4）</summary>
    public int Channel { get; set; } = 1;
}

/// <summary>
/// FA 下表面到 PD 测高的标定配置：<b>左、右工位各自独立标定</b>。
/// <para>
/// 左右工位的测高方向轴、相机、视觉模板、相机精度都不同，因此全部标定值按工位分开保存；
/// 节点运行时按<b>流程工位</b>（<c>context["WorkPos"]</c>）取对应工位的标定值，
/// 同一份流程在左/右工位执行时自动使用各自的标定值。
/// </para>
/// </summary>
[ConfigPath("标定/FA下表面PD测高")]
public class FaPdCalibrationConfig
{
    private FaPdCalibrationStationConfig? _left;
    private FaPdCalibrationStationConfig? _right;

    /// <summary>左工位标定值</summary>
    public FaPdCalibrationStationConfig Left
    {
        get => _left ??= new FaPdCalibrationStationConfig();
        set => _left = value;
    }

    /// <summary>右工位标定值</summary>
    public FaPdCalibrationStationConfig Right
    {
        get => _right ??= new FaPdCalibrationStationConfig();
        set => _right = value;
    }

    /// <summary>取指定工位的标定值（0 / 未指定时回退为左工位）</summary>
    public FaPdCalibrationStationConfig GetCalibration(WorkPos station)
        => station == WorkPos.Right ? Right : Left;
}
