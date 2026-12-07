using System.ComponentModel.Composition;
using AFOCS.Devices.CameraLight;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.ViewModels;
using AFOCS.Framework.Modules.Toolbox;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Light;

/// <summary>设置 24V 光源亮度节点：选择光源控制器通道并设置亮度（0~255）。</summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.CameraLight24V", "设置24V光源亮度", "设备")]
[ToolboxItem(typeof(NodeEditorDocumentViewModel), "设置24V光源亮度", "设备")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1),
 CategoryOrder("输入", 2),
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class CameraLight24VNodeDefinition(ICameraLight24V cameraLight, ILogger logger)
    : LightBrightnessNodeBase(logger)
{
    protected override ICameraLight Light => cameraLight;

    protected override string LightName => "24V光源";
}
