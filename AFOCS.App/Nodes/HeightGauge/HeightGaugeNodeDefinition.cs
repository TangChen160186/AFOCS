using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Models;
using AFOCS.Devices.HeightGauge;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.HeightGauge;

/// <summary>
/// 测高仪读取节点：从指定通道读取高度值，输出 Height 给下游节点。
/// 通道可选「跟随标定配置」：此时按<b>流程工位</b>（context["WorkPos"]）取该工位
/// FA 下表面 PD 测高标定里记录的测高仪通道，保证运行时读的通道与标定时一致。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.HeightGauge", "测高仪读取", "设备")]
[Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "测高仪读取", "设备")]
[CategoryOrder("基础", 0), 
 CategoryOrder("配置", 1), 
 CategoryOrder("输入", 2), 
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class HeightGaugeNodeDefinition(IHeightGauge heightGauge, IConfigService configService, ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    /// <summary>「跟随标定配置」选项值：按流程工位取标定配置里记录的测高仪通道。</summary>
    public const int FollowCalibrationChannel = 0;

    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Height", "高度值", NodePortType.Double, false)]
    [Category("输出")]
    public double Height { get; set; }

    // ========== 配置属性 ==========

    [DisplayName("通道")]
    [Description("测高仪通道 1~4；选「跟随标定配置」时按流程工位取该工位 FA 下表面 PD 测高标定中记录的通道（默认 1，与旧流程一致）")]
    [ItemsSource(typeof(HeightGaugeChannelItemsSource))]
    [Category("配置")]
    public int Channel
    {
        get;
        set => Set(ref field, value);
    } = 1;

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!heightGauge.IsConnected)
            throw new InvalidOperationException("测高仪读取节点：测高仪未连接，请先在设备配置中连接");

        var channel = await ResolveChannelAsync(context);

        // 测量期间停掉后台轮询，避免与本节点并发读写同一 TCP 连接导致偶发卡住；结束后恢复
        bool wasMonitoring = heightGauge.IsMonitoring;
        if (wasMonitoring)
            heightGauge.StopMonitoring();

        try
        {
            var result = await heightGauge.GetHeightAsync(channel);
            if (!result.IsSuccess)
                throw new InvalidOperationException($"测高仪读取节点：读取通道 {channel} 失败 - {result.Message}");

            Height = result.Data;
            logger.Information("测高仪读取节点：通道 {Channel} = {Height}", channel, result.Data);

            return new Dictionary<string, object?> { ["Height"] = result.Data };
        }
        finally
        {
            if (wasMonitoring)
                await heightGauge.StartMonitoring();
        }
    }

    /// <summary>
    /// 解析本次执行要读取的通道：显式通道直接使用；「跟随标定配置」按流程工位取标定配置里记录的通道。
    /// </summary>
    private async Task<int> ResolveChannelAsync(Dictionary<string, object?> context)
    {
        if (Channel != FollowCalibrationChannel)
            return Channel;

        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException(
                "测高仪读取节点：通道设为「跟随标定配置」时需要在流程上下文中获取工位（WorkPos），请确认已连接入口节点并设置工位");

        var calib = await configService.LoadAsync<FaPdCalibrationConfig>();
        var stationCalib = calib?.GetCalibration(station);
        if (stationCalib == null || !stationCalib.IsCalibrated)
            throw new InvalidOperationException(
                $"测高仪读取节点：{station.GetDescription()}尚未完成 FA 下表面 PD 测高标定，无法确定该工位应使用的测高仪通道；" +
                "请先在「FA下表面PD测高标定」面板完成该工位标定，或把通道改为具体通道号");

        return stationCalib.Channel;
    }
}

public class HeightGaugeChannelItemsSource : IItemsSource
{
    public ItemCollection GetValues()
    {
        var items = new ItemCollection
        {
            { HeightGaugeNodeDefinition.FollowCalibrationChannel, "跟随标定配置（按工位）" }
        };
        for (int i = 1; i <= 4; i++)
            items.Add(i, $"通道 {i}");
        return items;
    }
}
