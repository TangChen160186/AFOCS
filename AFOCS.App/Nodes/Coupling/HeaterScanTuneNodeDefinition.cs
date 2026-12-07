using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Devices.IspBoard;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.HeaterScan;

/// <summary>
/// 电压扫描节点：对指定工位做加热器电压扫描，找到每个通道使 MPDOut 最佳的电压 DAC 值，
/// 并将最佳 DAC 写入 HeaterDAC_P。
/// 每个通道输出两个端口：最佳 DAC 与最佳 MPDOut（端口数量 = 通道数 × 2）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.HeaterScanTune", "电压扫描", "耦合")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "电压扫描", "耦合")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class HeaterScanTuneNodeDefinition(IIspBoardDevice ispBoard, ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输入端口 ==========

    [DisplayName("开始电压(V)")]
    [NodePort("StartVoltage", "开始电压", NodePortType.Double, true)]
    [Category("输入")]
    public double StartVoltage
    {
        get;
        set => Set(ref field, value);
    } = 0.0;

    [DisplayName("结束电压(V)")]
    [NodePort("EndVoltage", "结束电压", NodePortType.Double, true)]
    [Category("输入")]
    public double EndVoltage
    {
        get;
        set => Set(ref field, value);
    } = 3.0;

    [DisplayName("扫描步长(V)")]
    [NodePort("StepVoltage", "扫描步长", NodePortType.Double, true)]
    [Category("输入")]
    public double StepVoltage
    {
        get;
        set => Set(ref field, value);
    } = 0.1;

    // ========== 配置属性 ==========

    [DisplayName("通道数")]
    [Description("扫描与写入的 DUT 通道数量，决定输出端口数量")]
    [Category("配置")]
    public int ChannelCount
    {
        get;
        set => Set(ref field, value);
    } = 8;

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        // 扫描期间独占硬件（电压转 DAC + 逐通道扫描 + 写入），停掉后台轮询避免干扰；完成后恢复
        bool wasMonitoring = ispBoard.IsMonitoring(station);
        if (wasMonitoring)
            ispBoard.StopMonitoring(station);

        try
        {
            var result = await ispBoard.HeaterScanTuneAsync(station, StartVoltage, EndVoltage, StepVoltage, ChannelCount);
            if (!result.IsSuccess)
                throw new InvalidOperationException($"电压扫描失败: {result.Message}");

            var outputs = new Dictionary<string, object?>();
            for (int i = 0; i < result.Data.BestDac.Length; i++)
            {
                outputs[$"Dac{i + 1}"] = (int)result.Data.BestDac[i];
                outputs[$"MpdOut{i + 1}"] = result.Data.BestMpdOut[i];
            }

            logger.Information("电压扫描节点完成：{pos} 返回 {count} 个通道结果", station, result.Data.BestDac.Length);
            return outputs;
        }
        finally
        {
            if (wasMonitoring)
                await ispBoard.StartMonitoring(station);
        }
    }
}
