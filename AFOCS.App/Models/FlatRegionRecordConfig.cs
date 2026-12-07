using AFOCS.Infrastructure;

namespace AFOCS.App.Models;

/// <summary>
/// 平坦区数据记录配置：配置平坦区数据 CSV 文件的输出目录与文件名基名，
/// 通过 <see cref="IConfigService"/> 持久化到 Configs/平坦区数据记录.json。
/// 文件名按「工位 × 类型（RX/TX）」拆分，与耦合数据记录保持一致。
/// </summary>
[ConfigPath("平坦区数据记录")]
public class FlatRegionRecordConfig
{
    /// <summary>是否启用平坦区数据记录（禁用时节点不写文件）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>输出目录（留空则不写文件）</summary>
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>文件名基名，最终为「基名_左.csv」「基名_右.csv」</summary>
    public string FileBaseName { get; set; } = "平坦区数据";
}
