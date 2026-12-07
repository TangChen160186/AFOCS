using AFOCS.Infrastructure;

namespace AFOCS.App.Models;

/// <summary>
/// 耗材配置：左右工位加电座 / 光纤的序列号与使用次数，以及耗材 SN 的格式规则。
/// 通过 IConfigService 持久化到 Configs/耗材.json。
/// </summary>
[ConfigPath("耗材")]
public class ConsumableConfig
{
    public StationConsumableInfo Left { get; set; } = new();

    public StationConsumableInfo Right { get; set; } = new();

    public ConsumableFormatSettings Format { get; set; } = new();
}

/// <summary>单个工位的耗材信息</summary>
public class StationConsumableInfo
{
    /// <summary>加电座序列号</summary>
    public string SocketSerialNumber { get; set; } = string.Empty;

    /// <summary>加电次数（插座）</summary>
    public int SocketPowerOnCount { get; set; }

    /// <summary>加电最大次数（插座），达到后提示更换</summary>
    public int SocketMaxPowerOnCount { get; set; } = 10000;

    /// <summary>光纤1（跳线1）序列号</summary>
    public string Fiber1SerialNumber { get; set; } = string.Empty;

    /// <summary>插拔次数（光纤1 / 跳线1）</summary>
    public int Fiber1InsertCount { get; set; }

    /// <summary>插拔最大次数（光纤1 / 跳线1），达到后提示更换</summary>
    public int Fiber1MaxInsertCount { get; set; } = 10000;

    /// <summary>光纤2（跳线2）序列号</summary>
    public string Fiber2SerialNumber { get; set; } = string.Empty;

    /// <summary>插拔次数（光纤2 / 跳线2）</summary>
    public int Fiber2InsertCount { get; set; }

    /// <summary>插拔最大次数（光纤2 / 跳线2），达到后提示更换</summary>
    public int Fiber2MaxInsertCount { get; set; } = 10000;
}

/// <summary>耗材 SN 格式规则（通用）</summary>
public class ConsumableFormatSettings
{
    /// <summary>光纤 SN 首字母</summary>
    public string FiberSnPrefix { get; set; } = "S";

    /// <summary>光纤 SN 长度</summary>
    public int FiberSnLength { get; set; } = 17;

    /// <summary>加电座 SN 首字母</summary>
    public string SocketSnPrefix { get; set; } = "S";

    /// <summary>加电座 SN 长度</summary>
    public int SocketSnLength { get; set; } = 15;
}
