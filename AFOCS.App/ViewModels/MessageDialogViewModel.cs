using System.ComponentModel.Composition;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels;

/// <summary>
/// 消息提示弹窗：仅含「确定」按钮的简单模态对话框，用于流程中的消息提示。
/// 标题与内容由调用方在显示前设置。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class MessageDialogViewModel : PropertyChangedBase
{
    private string _title = "提示";
    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    private string _message = string.Empty;
    public string Message
    {
        get => _message;
        set => Set(ref _message, value);
    }
}
