using System.ComponentModel.Composition;
using System.Windows;
using AFOCS.App.ViewModels;
using AFOCS.Framework.Framework.Commands;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.Commands;

[CommandHandler]
public class ViewSystemCalibrationCommandHandler : CommandHandlerBase<ViewSystemCalibrationCommandDefinition>
{
    private static Window? _window;
    private static SystemCalibrationViewModel? _viewModel;

    public override Task Run(Command command) => EnsureWindowAsync(WorkPos.Left);

    /// <summary>确保系统校准窗口已打开并切换到指定工位；已打开则激活到最前。</summary>
    public static async Task EnsureWindowAsync(WorkPos station)
    {
        if (_viewModel != null && _window != null)
        {
            _viewModel.SelectedStation = station;
            BringToFront(_window);
            return;
        }

        _viewModel = IoC.Get<SystemCalibrationViewModel>();
        _viewModel.SelectedStation = station;
        await IoC.Get<IWindowManager>().ShowWindowAsync(_viewModel);

        _window = _viewModel.GetView() as Window;
        if (_window != null)
            _window.Closed += (_, _) => { _window = null; _viewModel = null; };
    }

    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Topmost = true;   // 临时置顶以便激活后位于最前
        window.Activate();
        window.Topmost = false;  // 激活后立即取消置顶
    }
}
