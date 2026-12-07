using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Devices.IO;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.IO;

/// <summary>
/// 读取IO状态节点：读取指定输入信号当前状态（逻辑值，已考虑有效电平），通过 Bool 端口输出，
/// 供条件判断等节点使用。为纯数据节点，不参与执行流。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.IoState", "读取IO状态", "设备")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "读取IO状态", "设备")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2), CategoryOrder("输出", 3)]
[method: ImportingConstructor]
public class IoStateNodeDefinition(
    IIoDevice ioDevice,
    ILogger logger) : NodeDefinitionBase, IExecutableNode
{
    [DisplayName("IO输入信号")]
    [ItemsSource(typeof(IoInputItemsSource))]
    [Category("配置")]
    public AllInputs Signal
    {
        get;
        set => Set(ref field, value);
    }

    [Browsable(false)]
    [NodePort("State", "状态", NodePortType.Bool, false)]
    [Category("输出")]
    public bool State
    {
        get;
        set => Set(ref field, value);
    }

    public Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        State = ioDevice.GetState(Signal);
        logger.Information("读取IO状态: {Signal} = {State}", Signal, State);

        return Task.FromResult(new Dictionary<string, object?>
        {
            ["State"] = State,
        });
    }
}