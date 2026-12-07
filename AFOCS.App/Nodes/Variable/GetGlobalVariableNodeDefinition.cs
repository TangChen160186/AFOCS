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
/// 获取全局变量节点：读取指定全局变量在**当前工位**的值并输出给下游节点。
/// 全局变量分左/右工位各自持值，工位由入口节点传入（context["WorkPos"]）。
/// 与「设置全局变量」节点配合，用于跨流程共享数据。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.GetGlobalVariable", "获取全局变量", "变量", HasExecutionInput = true, HasExecutionOutput = true)]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "获取全局变量", "变量")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输出", 2)]
[method: ImportingConstructor]
public class GetGlobalVariableNodeDefinition(IGlobalVariableService variableService, ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输出端口 ==========

    [JsonIgnore]
    [ReadOnly(true)]
    [NodePort("Value", "值", NodePortType.Double, false)]
    [Category("输出")]
    [DisplayName("值")]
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
            throw new InvalidOperationException("获取全局变量节点：未选择变量");

        if (!context.TryGetValue("WorkPos", out var workPosObj) || workPosObj is not WorkPos station)
            throw new InvalidOperationException("流程上下文缺少工位（WorkPos），请确认已连接入口节点并设置工位");

        var item = variableService.FindById(VariableId)
            ?? throw new InvalidOperationException($"获取全局变量节点：未找到变量（Id: {VariableId}），请重新选择");

        var value = item.GetValue(station);
        Value = value;
        logger.Information("获取全局变量节点：{Name}（{Station}） = {Value}", item.Name, station, value);

        return Task.FromResult(new Dictionary<string, object?> { ["Value"] = value });
    }
}
