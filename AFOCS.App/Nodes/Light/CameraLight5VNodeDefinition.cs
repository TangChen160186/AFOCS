using System.ComponentModel.Composition;
using AFOCS.Devices.CameraLight;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.ViewModels;
using AFOCS.Framework.Modules.Toolbox;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Light;

/// <summary>
/// 设置 5V 光源亮度节点：选择光源控制器通道并设置亮度（0~255）。
/// <para>
/// TypeId 仍为 <c>App.CameraLight</c>（历史原因，改名会让已有流程文件找不到节点），
/// 仅显示名改为「设置5V光源亮度」。
/// </para>
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.CameraLight", "设置5V光源亮度", "设备")]
[ToolboxItem(typeof(NodeEditorDocumentViewModel), "设置5V光源亮度", "设备")]
[CategoryOrder("基础", 0),
 CategoryOrder("配置", 1),
 CategoryOrder("输入", 2),
 CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class CameraLight5VNodeDefinition(ICameraLight5V cameraLight, ILogger logger)
    : LightBrightnessNodeBase(logger)
{
    protected override ICameraLight Light => cameraLight;

    protected override string LightName => "5V光源";
}
