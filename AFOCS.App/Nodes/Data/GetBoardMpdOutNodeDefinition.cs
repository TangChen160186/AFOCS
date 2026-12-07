using System.ComponentModel.Composition;
using AFOCS.Devices.IspBoard;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.ViewModels;
using AFOCS.Framework.Modules.Toolbox;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace AFOCS.App.Nodes.Data;

/// <summary>获取板卡 MPD_OUT 节点：实时读取当前工位 ISP 板各通道的 MPD_OUT 并输出。</summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.GetBoardMpdOut", "获取板卡MPD_OUT", "数据")]
[ToolboxItem(typeof(NodeEditorDocumentViewModel), "获取板卡MPD_OUT", "数据")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1)]
[method: ImportingConstructor]
public class GetBoardMpdOutNodeDefinition(IIspBoardDevice ispBoard, ILogger logger)
    : GetBoardMpdNodeBase(ispBoard, logger)
{
    protected override bool UseMpdIn => false;

    protected override string ValueLabel => "MPD_OUT";
}
