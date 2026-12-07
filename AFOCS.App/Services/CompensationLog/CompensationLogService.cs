using System.ComponentModel.Composition;
using System.Globalization;
using System.IO;
using System.Text;
using AFOCS.App.Models;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Services.CompensationLog;

/// <summary>
/// 补偿日志输出服务：把每次补偿修改写入 Excel 表格日志。
/// 采用 Excel 2003 XML（SpreadsheetML）格式（.xls，Excel 可直接打开），无需第三方库。
/// 输出目录来自「生产信息」配置的 <see cref="ProductionInfoConfig.LogDirectory"/>；未配置时不输出。
/// </summary>
public interface ICompensationLogService
{
    CompensationLogResult Write(CompensationLogData data);
}

/// <summary>一次补偿日志的数据</summary>
public sealed class CompensationLogData
{
    /// <summary>日志标题，如「左工位差损补偿修改日志」</summary>
    public required string Title { get; init; }

    /// <summary>工位（用于文件名与表头），如「左工位」「右工位」「通用」</summary>
    public required string Station { get; init; }

    /// <summary>当前补偿值明细（项目名 → 当前值）</summary>
    public required IReadOnlyList<CompensationLogRow> Rows { get; init; }
}

/// <summary>日志中的一行：项目名与当前值</summary>
public readonly record struct CompensationLogRow(string Name, string Value);

/// <summary>写入结果</summary>
public sealed record CompensationLogResult(bool Success, string? FilePath, string Message);

[Export(typeof(ICompensationLogService))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class CompensationLogService : ICompensationLogService
{
    private readonly IConfigService _configService;
    private readonly ILogger _logger;

    [ImportingConstructor]
    public CompensationLogService(IConfigService configService, ILogger logger)
    {
        _configService = configService;
        _logger = logger;
    }

    public CompensationLogResult Write(CompensationLogData data)
    {
        try
        {
            // 代码库既有约定：配置读取为同步实现（JsonHelper.ReadFromFileAsync 内部无 await），
            // 用 Task.Run 包裹同步等待是安全的。
            var config = Task.Run(() => _configService.LoadAsync<ProductionInfoConfig>()).GetAwaiter().GetResult();
            var dir = config?.LogDirectory?.Trim();
            if (string.IsNullOrWhiteSpace(dir))
                return new CompensationLogResult(false, null,
                    "未配置日志输出目录，已跳过补偿日志（请在「生产信息」设置中选择输出目录）");

            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var now = DateTime.Now;
            var fileName = $"{now:yyyyMMdd_HHmmss_fff}_{Sanitize(data.Station)}.xls";
            var filePath = Path.Combine(dir, fileName);

            File.WriteAllText(filePath, BuildSpreadsheet(data, now), new UTF8Encoding(true));
            _logger.Information("补偿日志已写入: {Path}", filePath);
            return new CompensationLogResult(true, filePath, $"补偿日志已保存：{fileName}");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "补偿日志写入失败");
            return new CompensationLogResult(false, null, "补偿日志写入失败，请查看日志");
        }
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Where(c => !invalid.Contains(c)).ToArray());
    }

    private static string BuildSpreadsheet(CompensationLogData data, DateTime now)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        sb.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\"");
        sb.AppendLine(" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
        sb.AppendLine(" <Styles>");
        sb.AppendLine("  <Style ss:ID=\"Title\"><Font ss:Bold=\"1\" ss:Size=\"14\"/></Style>");
        sb.AppendLine("  <Style ss:ID=\"Meta\"><Font ss:Color=\"#808080\"/></Style>");
        sb.AppendLine("  <Style ss:ID=\"Header\"><Font ss:Bold=\"1\"/><Interior ss:Color=\"#DDEBF7\" ss:Pattern=\"Solid\"/></Style>");
        sb.AppendLine(" </Styles>");
        sb.AppendLine(" <Worksheet ss:Name=\"补偿日志\">");
        sb.AppendLine("  <Table>");

        sb.Append("   <Row><Cell ss:StyleID=\"Title\"><Data ss:Type=\"String\">");
        sb.Append(Escape(data.Title));
        sb.AppendLine("</Data></Cell></Row>");

        sb.Append("   <Row><Cell ss:StyleID=\"Meta\"><Data ss:Type=\"String\">保存时间：");
        sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        sb.AppendLine("</Data></Cell></Row>");

        sb.Append("   <Row><Cell ss:StyleID=\"Meta\"><Data ss:Type=\"String\">工位：");
        sb.Append(Escape(data.Station));
        sb.AppendLine("</Data></Cell></Row>");

        sb.AppendLine("   <Row/>");

        sb.AppendLine("   <Row><Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">项目</Data></Cell><Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">当前值</Data></Cell></Row>");

        foreach (var row in data.Rows)
        {
            sb.Append("   <Row><Cell><Data ss:Type=\"String\">");
            sb.Append(Escape(row.Name));
            sb.Append("</Data></Cell>");
            AppendValueCell(sb, row.Value);
            sb.AppendLine("</Row>");
        }

        sb.AppendLine("  </Table>");
        sb.AppendLine(" </Worksheet>");
        sb.AppendLine("</Workbook>");
        return sb.ToString();
    }

    private static void AppendValueCell(StringBuilder sb, string value)
    {
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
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

    private static string Escape(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        return text
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");
    }
}
