using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Flow;

/// <summary>
/// 报错节点：执行时抛出异常，立即终止流程并在流程监控中标记该节点失败。
/// 错误信息由用户在属性面板填写，用于在特定分支（如条件判断的「假」分支）主动中止流程。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.Error", "报错", "流程")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "报错", "流程")]
[CategoryOrder("配置", 0), CategoryOrder("输入", 1)]
[method: ImportingConstructor]
public class ErrorNodeDefinition(ILogger logger) : NodeDefinitionBase, IExecutableNode
{
    [DisplayName("错误信息")]
    [Description("执行到该节点时抛出的错误信息，用于主动终止流程；未连接输入端口时使用此值")]
    [Category("配置")]
    public string Message
    {
        get;
        set => Set(ref field, value);
    } = "流程执行出错";

    [JsonIgnore]
    [NodePort("ErrorInput", "错误信息", NodePortType.String, true)]
    [Category("输入")]
    [DisplayName("错误信息")]
    [Description("连接其它节点的字符串输出（如视觉检测的「错误信息」），有连线时优先使用该值")]
    public string? ErrorInput { get; set; }

    public Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        var message = !string.IsNullOrWhiteSpace(ErrorInput) ? ErrorInput : Message;
        if (string.IsNullOrWhiteSpace(message))
            message = "流程执行出错";

        logger.Error("报错节点触发：{Message}", message);
        throw new InvalidOperationException(message);
    }
}
