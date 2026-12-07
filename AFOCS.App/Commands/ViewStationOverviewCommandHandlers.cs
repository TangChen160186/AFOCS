using System.ComponentModel.Composition;
using System.Windows;
using AFOCS.App.ViewModels;
using AFOCS.Framework.Framework.Commands;
using Caliburn.Micro;

namespace AFOCS.App.Commands;

[CommandHandler]
public class ViewLeftStationOverviewCommandHandler : CommandHandlerBase<ViewLeftStationOverviewCommandDefinition>
{
    private static Window? _window;

    public override async Task Run(Command command) => await EnsureWindowAsync();

    /// <summary>确保左工位总览窗口已打开。已打开则激活到最前；否则创建显示。返回窗口实例。</summary>
    public static async Task<Window?> EnsureWindowAsync()
    {
        if (_window != null)
        {
            BringToFront(_window);
            return _window;
        }

        var viewModel = IoC.Get<LeftStationOverviewViewModel>();
        await IoC.Get<IWindowManager>().ShowWindowAsync(viewModel);

        _window = viewModel.GetView() as Window;
        if (_window != null)
        {
            _window.Closed += (_, _) => _window = null;
        }
        return _window;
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

[CommandHandler]
public class ViewRightStationOverviewCommandHandler : CommandHandlerBase<ViewRightStationOverviewCommandDefinition>
{
    private static Window? _window;

    public override async Task Run(Command command) => await EnsureWindowAsync();

    /// <summary>确保右工位总览窗口已打开。已打开则激活到最前；否则创建显示。返回窗口实例。</summary>
    public static async Task<Window?> EnsureWindowAsync()
    {
        if (_window != null)
        {
            BringToFront(_window);
            return _window;
        }

        var viewModel = IoC.Get<RightStationOverviewViewModel>();
        await IoC.Get<IWindowManager>().ShowWindowAsync(viewModel);

        _window = viewModel.GetView() as Window;
        if (_window != null)
        {
            _window.Closed += (_, _) => _window = null;
        }
        return _window;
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