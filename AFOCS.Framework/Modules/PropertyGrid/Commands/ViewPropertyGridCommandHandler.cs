using AFOCS.Framework.Framework.Commands;
using AFOCS.Framework.Framework.Results;
using Caliburn.Micro;

namespace AFOCS.Framework.Modules.PropertyGrid.Commands
{
    [CommandHandler]
    public class ViewPropertyGridCommandHandler : CommandHandlerBase<ViewPropertyGridCommandDefinition>
    {
        public override async Task Run(Command command)
        {
            await Show.Tool<IPropertyGridTool>().ExecuteAsync();
        }
    }
}
