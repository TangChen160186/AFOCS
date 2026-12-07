using System.Windows.Input;
using AFOCS.Framework.Framework.Services;
using Caliburn.Micro;

namespace AFOCS.Framework.Framework.Commands
{
    public class TargetableCommand : ICommand
    {
        private readonly Command _command;
        private readonly ICommandRouter _commandRouter;
        private readonly IPermissionService _permissionService;

        public TargetableCommand(Command command)
        {
            _command = command;
            _commandRouter = IoC.Get<ICommandRouter>();
            _permissionService = IoC.Get<IPermissionService>();
        }

        public bool CanExecute(object parameter)
        {
            if (!_command.CommandDefinition.IsList && !_permissionService.IsCommandAllowed(_command.CommandDefinition.Name))
                return false;

            var commandHandler = _commandRouter.GetCommandHandler(_command.CommandDefinition);
            if (commandHandler == null)
                return false;

            commandHandler.Update(_command);

            return _command.Enabled;
        }

        public async void Execute(object parameter)
        {
            if (!_command.CommandDefinition.IsList && !_permissionService.IsCommandAllowed(_command.CommandDefinition.Name))
                return;

            var commandHandler = _commandRouter.GetCommandHandler(_command.CommandDefinition);
            if (commandHandler == null)
                return;

            await commandHandler.Run(_command);
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }
    }
}
