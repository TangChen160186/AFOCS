using System.ComponentModel;
using AFOCS.Infrastructure;

namespace AFOCS.App.Models;

/// <summary>
/// 手柄点动方向配置：按左/右工位分别控制手柄面板各运动轴按钮的移动方向是否反向。
/// 通过 IConfigService 持久化到 Configs/手柄/方向.json。
/// 默认值与历史硬编码行为保持一致（相机 Y、左旋转 Z、右旋转 X/Y/Z 反向）。
/// </summary>
[ConfigPath("手柄/方向")]
public class GamepadDirectionConfig
{
    [DisplayName("左工位")]
    [Description("左工位各运动轴的点动方向")]
    public StationGamepadDirection Left { get; set; } = new();

    [DisplayName("右工位")]
    [Description("右工位各运动轴的点动方向")]
    public StationGamepadDirection Right { get; set; } = new();
}

/// <summary>单个工位内的手柄各运动轴方向开关</summary>
public class StationGamepadDirection
{
    [DisplayName("相机轴（总线）")]
    [Description("上相机 X/Y/Z 与侧相机 Y 轴的点动方向")]
    public CameraAxisDirection Camera { get; set; } = new();

    [DisplayName("左旋转轴（总线）")]
    [Description("左耦合 θX/θY/θZ 轴的点动方向")]
    public ThreeAxisDirection LeftRot { get; set; } = new() { Z = true };

    [DisplayName("右旋转轴（总线）")]
    [Description("右耦合 θX/θY/θZ 轴的点动方向")]
    public ThreeAxisDirection RightRot { get; set; } = new() { X = true, Y = true, Z = true };

    [DisplayName("雅克贝斯 L")]
    [Description("雅克贝斯 L 耦合 X/Y/Z 轴的点动方向")]
    public ThreeAxisDirection AkribisL { get; set; } = new();

    [DisplayName("雅克贝斯 R")]
    [Description("雅克贝斯 R 耦合 X/Y/Z 轴的点动方向")]
    public ThreeAxisDirection AkribisR { get; set; } = new();
}

/// <summary>相机轴方向开关（含侧相机 Y）</summary>
public class CameraAxisDirection
{
    [DisplayName("X 反向")]
    public bool X { get; set; }

    [DisplayName("Y 反向")]
    public bool Y { get; set; } = true;

    [DisplayName("Z 反向")]
    public bool Z { get; set; }

    [DisplayName("侧相机反向")]
    public bool Side { get; set; }

    public bool IsInverted(string axisId) => axisId switch
    {
        "X" => X,
        "Y" => Y,
        "Z" => Z,
        "Side" => Side,
        _ => false,
    };
}

/// <summary>三轴方向开关（X/Y/Z）</summary>
public class ThreeAxisDirection
{
    [DisplayName("X 反向")]
    public bool X { get; set; }

    [DisplayName("Y 反向")]
    public bool Y { get; set; }

    [DisplayName("Z 反向")]
    public bool Z { get; set; }

    public bool IsInverted(string axisId) => axisId switch
    {
        "X" => X,
        "Y" => Y,
        "Z" => Z,
        _ => false,
    };
}
