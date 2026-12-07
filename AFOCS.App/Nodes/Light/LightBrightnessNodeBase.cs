using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using AFOCS.Devices.CameraLight;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Light;

/// <summary>
/// 光源亮度节点基类：选择光源控制器通道并设置亮度（0~255）。
/// 5V / 24V 光源各有一个子类，仅「设备、名称、TypeId」不同，逻辑完全一致。
/// </summary>
public abstract class LightBrightnessNodeBase(ILogger logger) : NodeDefinitionBase, IExecutableNode
{
    /// <summary>本节点控制的光源控制器（由子类注入）。</summary>
    protected abstract ICameraLight Light { get; }

    /// <summary>光源名称，用于日志与异常提示。</summary>
    protected abstract string LightName { get; }

    [DisplayName("通道")]
    [ItemsSource(typeof(LightChannelItemsSource))]
    [Category("配置")]
    public CameraLightChannel Channel
    {
        get;
        set => Set(ref field, value);
    } = CameraLightChannel.A;

    [DisplayName("亮度(0-255)")]
    [Range(0, 255)]
    [Category("配置")]
    public byte Brightness
    {
        get;
        set => Set(ref field, value);
    } = 128;

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!Light.IsConnected)
            throw new InvalidOperationException($"{LightName}未连接，请先在设备配置中连接");

        var result = await Light.SetLightBrightnessAsync(Channel, Brightness);
        if (!result.IsSuccess)
        {
            var errInfo = $"设置{LightName}亮度失败: {result.Message}";
            logger.Error(errInfo);
            throw new InvalidOperationException(errInfo);
        }

        logger.Information("设置{LightName}亮度: 通道 {Channel} = {Brightness}", LightName, Channel, Brightness);
        return new Dictionary<string, object?>();
    }
}
