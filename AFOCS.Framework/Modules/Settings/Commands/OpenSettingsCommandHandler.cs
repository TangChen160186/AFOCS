using System.ComponentModel.Composition;
using System.Windows;
using AFOCS.Framework.Framework.Commands;
using AFOCS.Framework.Modules.Settings.ViewModels;
using Caliburn.Micro;

namespace AFOCS.Framework.Modules.Settings.Commands
{
    [CommandHandler]
    public class OpenSettingsCommandHandler : CommandHandlerBase<OpenSettingsCommandDefinition>
    {
        private readonly IWindowManager _windowManager;
        private static Window? _window;

        [ImportingConstructor]
        public OpenSettingsCommandHandler(IWindowManager windowManager)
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

            var viewModel = IoC.Get<SettingsViewModel>();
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
}
