using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Devices.Camera;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure.Extensions;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Vision;

/// <summary>
/// 设置相机曝光节点：为指定相机设置曝光时间（微秒）。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.SetCameraExposure", "设置相机曝光", "视觉")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "设置相机曝光", "视觉")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1)]
public class SetCameraExposureNodeDefinition : NodeDefinitionBase, IExecutableNode
{
    private readonly Dictionary<string, ICamera> _cameraMap;

    [ImportingConstructor]
    public SetCameraExposureNodeDefinition([ImportMany] IEnumerable<ICamera> cameras)
    {
        CameraNameRegistry.Register(cameras);
        _cameraMap = cameras.ToDictionary(c => c.GetType().GetDescription());
    }

    // ========== 配置属性 ==========

    [DisplayName("相机")]
    [ItemsSource(typeof(CameraCaptureNodeDefinition.CameraItemsSource))]
    [Category("配置")]
    public string CameraName
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    [DisplayName("曝光时间(us)")]
    [Description("曝光时间，单位微秒")]
    [Category("配置")]
    public double ExposureTimeUs
    {
        get;
        set => Set(ref field, value);
    } = 1000;

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (string.IsNullOrWhiteSpace(CameraName))
            throw new InvalidOperationException("设置相机曝光节点：未选择相机");
        if (!_cameraMap.TryGetValue(CameraName, out var camera))
            throw new InvalidOperationException($"设置相机曝光节点：未找到相机 \"{CameraName}\"，可用：{string.Join(", ", _cameraMap.Keys)}");
        if (ExposureTimeUs <= 0)
            throw new InvalidOperationException("设置相机曝光节点：曝光时间必须大于 0");

        var result = await camera.SetExposureAsync(ExposureTimeUs);
        if (!result.IsSuccess)
            throw new InvalidOperationException($"设置相机曝光节点：{CameraName} 设置曝光失败 - {result.Message}");

        return new Dictionary<string, object?>();
    }
}
