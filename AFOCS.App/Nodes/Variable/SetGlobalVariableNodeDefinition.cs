using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text.Json.Serialization;
using AFOCS.App.Services;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;

namespace AFOCS.App.Nodes.Variable;

/// <summary>
/// 设置全局变量节点：把输入值写入指定全局变量在**当前工位**的值（跨流程持久化），
/// 供后续「获取全局变量」节点读取。工位由入口节点传入（context["WorkPos"]）。
/// 变量需先在全局变量面板中定义。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.SetGlobalVariable", "设置全局变量", "变量", HasExecutionInput = true, HasExecutionOutput = true)]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "设置全局变量", "变量")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2)]
[method: ImportingConstructor]
public class SetGlobalVariableNodeDefinition(IGlobalVariableService variableService, ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输入端口 ==========

    [JsonIgnore]
    [Browsable(false)]
    [NodePort("Value", "值", NodePortType.Double, true)]
    [Category("输入")]
    public double Value { get; set; }

    // ========== 配置属性 ==========

    [DisplayName("变量")]
    [Editor(typeof(GlobalVariableEditor), typeof(GlobalVariableEditor))]
    [Category("配置")]
    public Guid VariableId
    {
        get;
        set => Set(ref field, value);
    }

    // ========== 执行 ==========

    public Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (VariableId == Guid.Empty)
            throw new InvalidOperationException("设置全局变量节点：未选择变量");

        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        variableService.Set(VariableId, station, Value);
        logger.Information("设置全局变量节点：{Id}（{Station}） = {Value}", VariableId, station, Value);

        return Task.FromResult(new Dictionary<string, object?>());
    }
}
