using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Windows;
using AFOCS.App.Commands;
using AFOCS.App.ViewModels;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using Caliburn.Micro;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;
using System.Text.Json.Serialization;

namespace AFOCS.App.Nodes.Flow;

/// <summary>
/// 消息提示节点：在当前工位总览窗口上弹出仅含「确定」按钮的模态消息框，
/// 阻塞流程执行，操作员点击「确定」后继续执行后续节点。
/// 工位由入口节点传入（context["WorkPos"]），消息框以对应工位总览窗口为宿主。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.ShowMessage", "消息提示", "基础")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "消息提示", "基础")]
[CategoryOrder("基础", 0), CategoryOrder("配置", 1), CategoryOrder("输入", 2)]
[method: ImportingConstructor]
public class ShowMessageNodeDefinition(ILogger logger)
    : NodeDefinitionBase, IExecutableNode
{
    // ========== 输入端口 ==========

    [JsonIgnore]
    [Browsable(false)]
    [NodePort("Value", "值", NodePortType.Any, true)]
    [Category("输入")]
    public object? Value { get; set; }

    // ========== 配置属性 ==========

    [DisplayName("标题")]
    [Category("配置")]
    public string Title
    {
        get;
        set => Set(ref field, value);
    } = "提示";

    [DisplayName("消息内容")]
    [Description("支持用 {} 作为占位符，将输入端口的值代入。例如「我想要{}fafa」")]
    [Category("配置")]
    public string Message
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        var workPos = context.TryGetValue(FlowExecutor.WorkPosKey, out var wp) && wp is WorkPos pos
            ? pos
            : default;

        // 以当前工位总览窗口作为消息框宿主（失败不影响弹窗，退化为无宿主显示）
        Window? owner = null;
        try
        {
            owner = workPos switch
            {
                WorkPos.Left => await ViewLeftStationOverviewCommandHandler.EnsureWindowAsync(),
                WorkPos.Right => await ViewRightStationOverviewCommandHandler.EnsureWindowAsync(),
                _ => null,
            };
        }
        catch (Exception ex)
        {
            logger.Warning(ex, "打开工位总览窗口失败，消息框将使用无宿主方式显示");
        }

        // 用输入端口的值替换消息中的 {} 占位符
        var message = Message.Replace("{}", Value?.ToString() ?? string.Empty);

        logger.Information("消息提示节点：{Title} - {Message}", Title, message);

        var dialog = IoC.Get<MessageDialogViewModel>();
        dialog.Title = Title;
        dialog.Message = message;

        // 模态窗口的 Owner 必须在显示前设置，因此手动创建窗口而非 WindowManager.ShowDialogAsync
        var view = ViewLocator.LocateForModel(dialog, null, null);
        if (view is Window window)
        {
            ViewModelBinder.Bind(dialog, view, null);
            if (owner != null)
            {
                window.Owner = owner;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                window.Topmost = true;
            }

            // 仅禁用对应工位总览窗口（窗口模态），避免 ShowDialog 把应用内所有窗口一并禁用。
            // 用非模态 Show + 等待 Closed 事件阻塞流程，点击「确定」后恢复并继续执行后续节点。
            var tcs = new TaskCompletionSource();
            EventHandler closedHandler = (_, _) => tcs.TrySetResult();
            window.Closed += closedHandler;

            if (owner != null)
                owner.IsEnabled = false;

            try
            {
                window.Show();
                await tcs.Task;
            }
            finally
            {
                if (owner != null)
                    owner.IsEnabled = true;
                window.Closed -= closedHandler;
            }
        }
        else
        {
            // 兜底：视图定位失败时退回系统消息框
            if (owner != null)
                MessageBox.Show(owner, message, Title, MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(message, Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        return new Dictionary<string, object?>();
    }
}
