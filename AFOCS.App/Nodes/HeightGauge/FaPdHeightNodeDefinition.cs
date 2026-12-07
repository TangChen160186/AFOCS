using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Models;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.HeightGauge;

/// <summary>
/// FA 下表面到 PD 测高计算节点。
/// 读取<b>当前流程工位</b>的标定值（P0/H0/Y0/Precision），结合运行时输入计算最终高度：
///   H_final = (P1 - P0) + H_pd - (Y1 - Y0) × Precision - H0
/// 标定值左右工位各自独立，工位由入口节点传入（context["WorkPos"]）。
/// 输入：
///   AxisPos(P1)  —— 来自「示教点坐标」节点（测高方向轴）
///   PdHeight(H_pd)—— 来自「测高仪读取」节点
///   PixelY(Y1)   —— 来自「视觉检测」节点的找点Y（PointY）
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.FaPdHeight", "FA下表面PD测高", "设备")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "FA下表面PD测高", "设备")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class FaPdHeightNodeDefinition(IConfigService configService, ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输入端口 ==========

    [DisplayName("轴位置")]
    [NodePort("AxisPos", "轴位置", NodePortType.Double, true)]
    [Category("输入")]
    public double AxisPos { get; set; }

    [DisplayName("PD高度")]
    [NodePort("PdHeight", "PD高度", NodePortType.Double, true)]
    [Category("输入")]
    public double PdHeight { get; set; }

    [DisplayName("像素Y")]
    [NodePort("PixelY", "像素Y", NodePortType.Double, true)]
    [Category("输入")]
    public double PixelY { get; set; }

    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Height", "高度", NodePortType.Double, false)]
    [Category("输出")]
    public double Height { get; set; }

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("FA下表面PD测高节点：流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var calib = await configService.LoadAsync<FaPdCalibrationConfig>();
        var stationCalib = calib?.GetCalibration(station);
        if (stationCalib == null || !stationCalib.IsCalibrated)
            throw new InvalidOperationException(
                $"FA下表面PD测高节点：{station.GetDescription()}尚未标定，请先在标定界面完成该工位的标定");

        var deltaAxis = Math.Abs(AxisPos - stationCalib.AxisPosition);
        var deltaPixel = (PixelY - stationCalib.PixelY) * stationCalib.Precision;
        var height = deltaAxis + PdHeight - deltaPixel - stationCalib.HeightValue;

        Height = height;
        logger.Information(
            "FA下表面PD测高节点：工位={Station}, AxisPos={AxisPos}, PdHeight={PdHeight}, PixelY={PixelY}, Height={Height}",
            station, AxisPos, PdHeight, PixelY, height);

        return new Dictionary<string, object?> { ["Height"] = height };
    }
}
