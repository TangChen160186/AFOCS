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
/// IO 双信号输出节点：一次执行同时控制两个输出信号，分别设置各自的开/关状态。
/// 适用于需要同时控制两个信号的场景。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.IoInterlockOutput", "IO双信号输出", "设备")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "IO双信号输出", "设备")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1)]
[method: ImportingConstructor]
public class IoInterlockOutputNodeDefinition(
    IIoDevice ioDevice,
    ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{    
    [DisplayName("信号A")]
    [ItemsSource(typeof(IoOutputItemsSource))]
    [Category("配置")]
    public AllOutputs SignalA
    {
        get;
        set => Set(ref field, value);
    } = AllOutputs.TowerGreen;

    [DisplayName("信号A状态")]
    [Category("配置")]
    public bool SignalAOn
    {
        get;
        set => Set(ref field, value);
    } = true;

    [DisplayName("信号B")]
    [ItemsSource(typeof(IoOutputItemsSource))]
    [Category("配置")]
    public AllOutputs SignalB
    {
        get;
        set => Set(ref field, value);
    } = AllOutputs.TowerRed;

    [DisplayName("信号B状态")]
    [Category("配置")]
    public bool SignalBOn
    {
        get;
        set => Set(ref field, value);
    }

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (!ioDevice.IsConnected)
            throw new InvalidOperationException("IO 设备未连接，请先在设备配置中连接");

        var resultA = await ioDevice.WriteOutputAsync(SignalA, SignalAOn);
        if (!resultA.IsSuccess)
        {
            var errInfo = $"IO 输出 {SignalA} 失败: {resultA.Message}";
            logger.Error(errInfo);
            throw new InvalidOperationException(errInfo);
        }

        var resultB = await ioDevice.WriteOutputAsync(SignalB, SignalBOn);
        if (!resultB.IsSuccess)
        {
            var errInfo = $"IO 输出 {SignalB} 失败: {resultB.Message}";
            logger.Error(errInfo);
            throw new InvalidOperationException(errInfo);
        }

        logger.Information("IO 双信号输出：{SignalA} → {StateA}，{SignalB} → {StateB}",
            SignalA, SignalAOn ? "打开" : "关闭", SignalB, SignalBOn ? "打开" : "关闭");
        return new Dictionary<string, object?>();
    }
}
