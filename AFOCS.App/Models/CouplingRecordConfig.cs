using System.ComponentModel;
using AFOCS.Infrastructure;

namespace AFOCS.App.Models;

/// <summary>
/// 耦合数据记录配置：定义要写入 Excel 的自定义表头（列）与通道枚举，
/// 通过 <see cref="IConfigService"/> 持久化到 Configs/耦合数据记录.json。
/// 批次、SN 与「通道」为固定列，不可删除；此处仅保存自定义表头与通道可选值。
/// </summary>
[ConfigPath("耦合数据记录")]
public class CouplingRecordConfig
{
    /// <summary>是否启用耦合数据记录（禁用时节点不写文件）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>输出目录（留空则不写文件）</summary>
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>文件名基名，最终为「基名_左_RX.xls」「基名_左_TX.xls」「基名_右_RX.xls」「基名_右_TX.xls」</summary>
    public string FileBaseName { get; set; } = "耦合数据";

    /// <summary>通道枚举（节点「通道」属性可选值）</summary>
    public List<CouplingChannel> Channels { get; set; } =
    [
        new CouplingChannel { Name = "Ch1" },
        new CouplingChannel { Name = "Ch2" },
        new CouplingChannel { Name = "Ch3" },
        new CouplingChannel { Name = "Ch4" },
    ];

    /// <summary>自定义表头（SN、通道之外的其他列）</summary>
    public List<CouplingColumn> Columns { get; set; } = [];
}

/// <summary>通道：稳定 Id 供节点绑定与行寻址，Name 为显示 / 表头文字，Type 决定保存到哪个文件。</summary>
public class CouplingChannel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;

    /// <summary>通道类型（RX / TX），保存时按该类型拆成不同文件。</summary>
    public CouplingChannelType Type { get; set; } = CouplingChannelType.Rx;
}

/// <summary>通道类型：决定耦合数据保存到哪个文件。</summary>
public enum CouplingChannelType
{
    /// <summary>RX 通道（ISP 板 RSP 数据）</summary>
    [Description("RX")]
    Rx,

    /// <summary>TX 通道（雅克贝斯控制器光功率数据）</summary>
    [Description("TX")]
    Tx,
}

/// <summary>自定义表头列：稳定 Id 供节点绑定，Name 为 Excel 表头，Type 决定单元格类型。</summary>
public class CouplingColumn
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public CouplingColumnType Type { get; set; } = CouplingColumnType.Number;
}

/// <summary>表头单元格类型</summary>
public enum CouplingColumnType
{
    Number,
    Text,
}
