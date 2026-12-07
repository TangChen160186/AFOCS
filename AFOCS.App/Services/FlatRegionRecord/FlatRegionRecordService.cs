using System.ComponentModel.Composition;
using System.Globalization;
using System.IO;
using System.Text;
using AFOCS.App.Models;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.App.Services.FlatRegionRecord;

/// <summary>
/// 平坦区数据记录服务：把 RX/TX 单轴耦合节点计算出的平坦区采样点以 CSV 形式追加到本地文件。
/// 一次记录写多行，每行前两列为 SN、类型(RX/TX)，第三列为行标签（轴坐标 / 扫描步数 / CH{n}Power），
/// 其后为该行各采样点的值。按「工位 × 类型（RX/TX）」各写一个文件，文件名在设置页配置。
/// </summary>
public interface IFlatRegionRecordService
{
    /// <summary>追加一次平坦区记录（一次耦合扫描）。</summary>
    void AppendRecord(
        WorkPos workPos,
        string sn,
        string sourceType,
        IReadOnlyList<double> axisPositions,
        IReadOnlyList<int> stepNumbers,
        IReadOnlyList<(int Channel, IReadOnlyList<double> Values)> channelValues);
}

[Export(typeof(IFlatRegionRecordService))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class FlatRegionRecordService : IFlatRegionRecordService
{
    private readonly IConfigService _configService;
    private readonly ILogger _logger;
    private readonly object _gate = new();

    [ImportingConstructor]
    public FlatRegionRecordService(IConfigService configService, ILogger logger)
    {
        _configService = configService;
        _logger = logger;
    }

    public void AppendRecord(
        WorkPos workPos, string sn, string sourceType,
        IReadOnlyList<double> axisPositions,
        IReadOnlyList<int> stepNumbers,
        IReadOnlyList<(int Channel, IReadOnlyList<double> Values)> channelValues)
    {
        var config = LoadConfig();
        if (config == null || !config.Enabled)
            return;

        var dir = config.OutputDirectory?.Trim();
        if (string.IsNullOrWhiteSpace(dir))
            return;

        var filePath = BuildFilePath(dir, config.FileBaseName, workPos);
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        lock (_gate)
        {
            try
            {
                var parent = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                    Directory.CreateDirectory(parent);

                using var writer = new StreamWriter(filePath, true, new UTF8Encoding(true));

                WriteLine(writer, timestamp, sn, sourceType, "轴坐标", axisPositions);
                WriteLine(writer, timestamp, sn, sourceType, "扫描步数", stepNumbers);
                foreach (var (channel, values) in channelValues)
                    WriteLine(writer, timestamp, sn, sourceType, $"CH{channel}Power", values);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "写入平坦区数据失败: {Path}", filePath);
            }
        }
    }

    private static void WriteLine(StreamWriter writer, string timestamp, string sn, string sourceType, string label, IReadOnlyList<double> values)
    {
        var sb = new StringBuilder();
        sb.Append(EscapeField(timestamp)).Append(',')
          .Append(EscapeField(sn)).Append(',')
          .Append(EscapeField(sourceType)).Append(',')
          .Append(EscapeField(label));
        foreach (var v in values)
            sb.Append(',').Append(v.ToString("0.######", CultureInfo.InvariantCulture));
        writer.WriteLine(sb.ToString());
    }

    private static void WriteLine(StreamWriter writer, string timestamp, string sn, string sourceType, string label, IReadOnlyList<int> values)
    {
        var sb = new StringBuilder();
        sb.Append(EscapeField(timestamp)).Append(',')
          .Append(EscapeField(sn)).Append(',')
          .Append(EscapeField(sourceType)).Append(',')
          .Append(EscapeField(label));
        foreach (var v in values)
            sb.Append(',').Append(v.ToString(CultureInfo.InvariantCulture));
        writer.WriteLine(sb.ToString());
    }

    private FlatRegionRecordConfig? LoadConfig()
    {
        try
        {
            return Task.Run(() => _configService.LoadAsync<FlatRegionRecordConfig>()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "读取平坦区数据记录配置失败");
            return null;
        }
    }

    private static string BuildFilePath(string dir, string fileBaseName, WorkPos workPos)
    {
        var station = workPos == WorkPos.Right ? "右" : "左";
        var name = string.IsNullOrWhiteSpace(fileBaseName) ? "平坦区数据" : fileBaseName.Trim();
        return Path.Combine(dir, $"{Sanitize(name)}_{station}.csv");
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Where(c => !invalid.Contains(c)).ToArray());
    }

    private static string EscapeField(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        if (text.IndexOfAny([',', '"', '\r', '\n']) < 0)
            return text;

        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
