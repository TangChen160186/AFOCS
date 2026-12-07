using AFOCS.Infrastructure;

namespace AFOCS.App.Models;

/// <summary>单个功率计读数（TX 功率 / RX 回损），带槽位与通道标识。</summary>
public class OpticalCalibrationReading
{
    public int Slot { get; set; }
    public int Channel { get; set; }
    public double Value { get; set; }
}

/// <summary>单个 RSP 读数，带通道标识（0 起，与板卡一致）。</summary>
public class RspCalibrationReading
{
    public int Channel { get; set; }
    public double Value { get; set; }
}

/// <summary>一次校验的历史记录：时间、各通道当时读数、校验结果。</summary>
public class ShiftCalibrationHistoryEntry
{
    public DateTime Time { get; set; }

    /// <summary>按通道顺序保存的当前读数</summary>
    public List<double> Values { get; set; } = [];

    public bool IsSuccess { get; set; }
}

/// <summary>单个跳线的开班校准数据：标模值、校验历史与最近成功时间。</summary>
public class ShiftCalibrationJumperConfig
{
    /// <summary>是否已录入标模</summary>
    public bool IsCalibrated { get; set; }

    /// <summary>标模 TX 功率（槽位 + 通道 + 值）</summary>
    public List<OpticalCalibrationReading> TxReadings { get; set; } = [];

    /// <summary>标模 RX 回损（槽位 + 通道 + 值）</summary>
    public List<OpticalCalibrationReading> RxReadings { get; set; } = [];

    /// <summary>标模 RSP（通道 + 值）</summary>
    public List<RspCalibrationReading> RspReadings { get; set; } = [];

    /// <summary>最近一次校验成功的时间</summary>
    public DateTime? LastSuccessTime { get; set; }

    /// <summary>TX 功率校验历史</summary>
    public List<ShiftCalibrationHistoryEntry> TxHistory { get; set; } = [];

    /// <summary>RX 回损校验历史</summary>
    public List<ShiftCalibrationHistoryEntry> RxHistory { get; set; } = [];

    /// <summary>RSP 校验历史</summary>
    public List<ShiftCalibrationHistoryEntry> RspHistory { get; set; } = [];
}

/// <summary>单个工位的开班校准配置：两条跳线各自的标模、最大偏差（工位级共享）。</summary>
public class ShiftCalibrationStationConfig
{
    /// <summary>跳线1 的开班校准数据</summary>
    public ShiftCalibrationJumperConfig Jumper1 { get; set; } = new();

    /// <summary>跳线2 的开班校准数据</summary>
    public ShiftCalibrationJumperConfig Jumper2 { get; set; } = new();

    /// <summary>TX 功率最大偏差（dBm）</summary>
    public double TxMaxDeviation { get; set; } = 0.5;

    /// <summary>RX 回损最大偏差（dBm）</summary>
    public double RxMaxDeviation { get; set; } = 0.5;

    /// <summary>RSP 最大偏差</summary>
    public double RspMaxDeviation { get; set; } = 0.5;

    /// <summary>按跳线索引取对应的开班校准数据（0=跳线1，1=跳线2）。</summary>
    public ShiftCalibrationJumperConfig GetJumper(int index)
    {
        if (index == 1)
            return Jumper2 ??= new ShiftCalibrationJumperConfig();
        return Jumper1 ??= new ShiftCalibrationJumperConfig();
    }

    /// <summary>最近一次成功校验时间（取两条跳线中较新者）。</summary>
    public DateTime? GetLastSuccessTime()
    {
        var t1 = Jumper1?.LastSuccessTime;
        var t2 = Jumper2?.LastSuccessTime;
        if (t1 == null) return t2;
        if (t2 == null) return t1;
        return t1 > t2 ? t1 : t2;
    }
}

/// <summary>
/// 开班校准配置：左右工位各自独立保存标模、最大偏差与校验历史。
/// 校准比对逻辑：用当前读数与标模读数逐通道求偏差，任一通道偏差超过对应分项阈值即判定失败。
/// </summary>
[ConfigPath("标定/开班校准")]
public class ShiftCalibrationConfig
{
    private ShiftCalibrationStationConfig? _left;
    private ShiftCalibrationStationConfig? _right;

    public ShiftCalibrationStationConfig Left
    {
        get => _left ??= new ShiftCalibrationStationConfig();
        set => _left = value;
    }

    public ShiftCalibrationStationConfig Right
    {
        get => _right ??= new ShiftCalibrationStationConfig();
        set => _right = value;
    }

    public ShiftCalibrationStationConfig GetStation(WorkPos station)
        => station == WorkPos.Right ? Right : Left;

    /// <summary>开班校准有效期（小时）：超过上一次成功校验时间该时长即视为过期。0 或负数表示不限制。</summary>
    public double ValidityHours { get; set; } = 8;
}
