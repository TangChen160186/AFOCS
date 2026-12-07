using System.ComponentModel.Composition;
using System.Windows;
using AFOCS.App.ViewModels;
using AFOCS.Framework.Framework.Commands;
using Caliburn.Micro;

namespace AFOCS.App.Commands;

[CommandHandler]
public class ViewPermissionManagementCommandHandler : CommandHandlerBase<ViewPermissionManagementCommandDefinition>
{
    private readonly IWindowManager _windowManager;
    private static Window? _window;

    [ImportingConstructor]
    public ViewPermissionManagementCommandHandler(IWindowManager windowManager)
    {
        _windowManager = windowManager;
    }

    public override async Task Run(Command command)
    {
        if (_window != null)
        {
            BringToFront(_window);
            return;
        }

        var viewModel = IoC.Get<PermissionManagementViewModel>();
        await _windowManager.ShowWindowAsync(viewModel);

        _window = viewModel.GetView() as Window;
        if (_window != null)
            _window.Closed += (_, _) => _window = null;
    }

    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }
}
