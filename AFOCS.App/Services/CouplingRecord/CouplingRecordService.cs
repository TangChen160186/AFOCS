using System.ComponentModel.Composition;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;
using AFOCS.App.Models;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Services.CouplingRecord;

/// <summary>
/// 耦合数据记录服务：把流程节点写入的耦合数据记录到本地 Excel。
/// 采用 Excel 2003 XML（SpreadsheetML）格式（.xls，Excel 可直接打开），无需第三方库。
/// 表格布局：批次、SN、通道 为固定列，其余为自定义表头；一行由 (批次, 通道) 唯一确定，
/// 写入时命中即更新对应单元格，未命中则追加新行。批次在每次流程执行时由执行器生成，
/// 同一次执行内的多个写入节点共享同一批次，因此写到同一行的不同字段列。
/// 按「工位 × 通道类型（RX/TX）」各写一个文件。
/// </summary>
public interface ICouplingRecordService
{
    /// <summary>
    /// 写入一个单元格。批次由执行器注入上下文；SN 由节点从板卡读取后传入；通道 / 字段用配置中的稳定 Id。
    /// </summary>
    void WriteCell(WorkPos workPos, string runId, string sn, Guid channelId, Guid columnId, string value);
}

[Export(typeof(ICouplingRecordService))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class CouplingRecordService : ICouplingRecordService
{
    private const string Ss = "urn:schemas-microsoft-com:office:spreadsheet";

    private readonly IConfigService _configService;
    private readonly ILogger _logger;
    private readonly object _gate = new();

    /// <summary>每个文件已加载的行数据（键为文件完整路径）</summary>
    private readonly Dictionary<string, List<Row>> _rows = new();

    private sealed class Row
    {
        public required string RunId { get; init; }
        public required string Sn { get; init; }
        public required Guid ChannelId { get; init; }
        public Dictionary<Guid, string> Cells { get; } = new();
    }

    [ImportingConstructor]
    public CouplingRecordService(IConfigService configService, ILogger logger)
    {
        _configService = configService;
        _logger = logger;
    }

    public void WriteCell(WorkPos workPos, string runId, string sn, Guid channelId, Guid columnId, string value)
    {
        var config = LoadConfig();
        if (config == null || !config.Enabled)
            return;

        var dir = config.OutputDirectory?.Trim();
        if (string.IsNullOrWhiteSpace(dir))
            return;

        if (string.IsNullOrWhiteSpace(runId))
        {
            _logger.Warning("写入耦合数据被跳过：批次为空");
            return;
        }

        if (string.IsNullOrWhiteSpace(sn))
        {
            _logger.Warning("写入耦合数据被跳过：SN 为空");
            return;
        }

        var channel = config.Channels.FirstOrDefault(c => c.Id == channelId);
        if (channel == null)
        {
            _logger.Warning("写入耦合数据被跳过：配置中不存在通道 {ChannelId}", channelId);
            return;
        }

        var filePath = BuildFilePath(dir, config.FileBaseName, workPos, channel.Type);

        lock (_gate)
        {
            var rows = EnsureLoaded(filePath, config);
            var row = rows.FirstOrDefault(r => r.RunId == runId && r.ChannelId == channelId);
            if (row == null)
            {
                row = new Row { RunId = runId, Sn = sn, ChannelId = channelId };
                rows.Add(row);
            }
            row.Cells[columnId] = value;

            Persist(filePath, rows, config);
        }
    }

    private CouplingRecordConfig? LoadConfig()
    {
        // 既有约定：配置读取为同步实现，用 Task.Run 包裹同步等待是安全的
        try
        {
            return Task.Run(() => _configService.LoadAsync<CouplingRecordConfig>()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "读取耦合数据记录配置失败");
            return null;
        }
    }

    private static string BuildFilePath(string dir, string fileBaseName, WorkPos workPos, CouplingChannelType channelType)
    {
        var station = workPos == WorkPos.Right ? "右" : "左";
        var name = string.IsNullOrWhiteSpace(fileBaseName) ? "耦合数据" : fileBaseName.Trim();
        var type = channelType == CouplingChannelType.Tx ? "TX" : "RX";
        return Path.Combine(dir, $"{Sanitize(name)}_{station}_{type}.xls");
    }

    private List<Row> EnsureLoaded(string filePath, CouplingRecordConfig config)
    {
        if (_rows.TryGetValue(filePath, out var loaded))
            return loaded;

        var rows = new List<Row>();
        if (File.Exists(filePath))
        {
            try
            {
                rows = LoadFromFile(filePath, config);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "解析耦合数据文件失败，将重建: {Path}", filePath);
                rows = new List<Row>();
            }
        }

        _rows[filePath] = rows;
        return rows;
    }

    // ========== 文件解析 ==========

    private static List<Row> LoadFromFile(string filePath, CouplingRecordConfig config)
    {
        var ns = XNamespace.Get(Ss);
        var doc = XDocument.Load(filePath);
        var table = doc.Root?.Element(ns + "Worksheet")?.Element(ns + "Table");
        var xmlRows = table?.Elements(ns + "Row").ToList() ?? [];
        if (xmlRows.Count == 0)
            return [];

        var header = xmlRows[0].Elements(ns + "Cell").Select(GetCellText).ToList();
        int runIdx = header.FindIndex(h => h == "批次");
        int snIdx = header.FindIndex(h => h == "SN");
        int channelIdx = header.FindIndex(h => h == "通道");
        if (runIdx < 0 || snIdx < 0 || channelIdx < 0)
            return [];

        // 通道名 → 通道 Id；列名 → 列 Id（用于把已有文件的值映射回 Id）
        var channelByName = config.Channels
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .GroupBy(c => c.Name!)
            .ToDictionary(g => g.Key, g => g.First().Id);

        var columnByName = config.Columns
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .GroupBy(c => c.Name!)
            .ToDictionary(g => g.Key, g => g.First().Id);

        var rows = new List<Row>();
        foreach (var xmlRow in xmlRows.Skip(1))
        {
            var cells = xmlRow.Elements(ns + "Cell").Select(GetCellText).ToList();
            var runId = cells.Count > runIdx ? cells[runIdx] : string.Empty;
            var sn = cells.Count > snIdx ? cells[snIdx] : string.Empty;
            var channelName = cells.Count > channelIdx ? cells[channelIdx] : string.Empty;

            if (string.IsNullOrWhiteSpace(runId))
                continue;
            if (string.IsNullOrWhiteSpace(channelName))
                continue;
            if (!channelByName.TryGetValue(channelName, out var channelId))
                continue; // 已删除 / 改名的通道，无法寻址，跳过

            var row = new Row { RunId = runId, Sn = sn, ChannelId = channelId };
            for (int i = 0; i < header.Count; i++)
            {
                var columnName = header[i];
                if (!columnByName.TryGetValue(columnName, out var columnId))
                    continue;
                var value = cells.Count > i ? cells[i] : string.Empty;
                row.Cells[columnId] = value;
            }
            rows.Add(row);
        }
        return rows;
    }

    private static string GetCellText(XElement? cell)
    {
        if (cell == null) return string.Empty;
        var data = cell.Elements(XNamespace.Get(Ss) + "Data").FirstOrDefault();
        return data?.Value ?? string.Empty;
    }

    // ========== 文件生成 ==========

    private static void Persist(string filePath, IReadOnlyList<Row> rows, CouplingRecordConfig config)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(filePath, BuildSpreadsheet(rows, config), new UTF8Encoding(true));
    }

    private static string BuildSpreadsheet(IReadOnlyList<Row> rows, CouplingRecordConfig config)
    {
        var channelById = config.Channels
            .GroupBy(c => c.Id)
            .ToDictionary(g => g.Key, g => g.First().Name);

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        sb.AppendLine($"<Workbook xmlns=\"{Ss}\" xmlns:ss=\"{Ss}\">");
        sb.AppendLine(" <Styles>");
        sb.AppendLine("  <Style ss:ID=\"Header\"><Font ss:Bold=\"1\"/><Interior ss:Color=\"#DDEBF7\" ss:Pattern=\"Solid\"/></Style>");
        sb.AppendLine(" </Styles>");
        sb.AppendLine(" <Worksheet ss:Name=\"耦合数据\">");
        sb.AppendLine("  <Table>");

        // 表头：批次、SN、通道 固定列 + 自定义表头
        sb.AppendLine("   <Row>");
        sb.AppendLine("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">批次</Data></Cell>");
        sb.AppendLine("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">SN</Data></Cell>");
        sb.AppendLine("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">通道</Data></Cell>");
        foreach (var col in config.Columns)
        {
            sb.Append("    <Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">");
            sb.Append(Escape(col.Name));
            sb.AppendLine("</Data></Cell>");
        }
        sb.AppendLine("   </Row>");

        foreach (var row in rows)
        {
            sb.AppendLine("   <Row>");
            sb.Append("    <Cell><Data ss:Type=\"String\">").Append(Escape(row.RunId)).AppendLine("</Data></Cell>");
            sb.Append("    <Cell><Data ss:Type=\"String\">").Append(Escape(row.Sn)).AppendLine("</Data></Cell>");

            var channelName = channelById.TryGetValue(row.ChannelId, out var cn) ? cn : string.Empty;
            sb.Append("    <Cell><Data ss:Type=\"String\">").Append(Escape(channelName)).AppendLine("</Data></Cell>");

            foreach (var col in config.Columns)
            {
                var value = row.Cells.TryGetValue(col.Id, out var v) ? v : string.Empty;
                sb.Append("    ");
                AppendValueCell(sb, value, col.Type);
                sb.AppendLine();
            }
            sb.AppendLine("   </Row>");
        }

        sb.AppendLine("  </Table>");
        sb.AppendLine(" </Worksheet>");
        sb.AppendLine("</Workbook>");
        return sb.ToString();
    }

    private static void AppendValueCell(StringBuilder sb, string value, CouplingColumnType type)
    {
        if (type == CouplingColumnType.Number
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            sb.Append("<Cell><Data ss:Type=\"Number\">");
            sb.Append(number.ToString(CultureInfo.InvariantCulture));
            sb.Append("</Data></Cell>");
        }
        else
        {
            sb.Append("<Cell><Data ss:Type=\"String\">");
            sb.Append(Escape(value));
            sb.Append("</Data></Cell>");
        }
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Where(c => !invalid.Contains(c)).ToArray());
    }

    private static string Escape(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");
    }
}
