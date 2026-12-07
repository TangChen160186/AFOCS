using AFOCS.App.ViewModels;
using AFOCS.Framework.Framework.Commands;
using AFOCS.Framework.Framework.Results;
using Caliburn.Micro;

namespace AFOCS.App.Commands;

[CommandHandler]
public class ViewLightSourceControlCommandHandler : CommandHandlerBase<ViewLightSourceControlCommandDefinition>
{
    public override async Task Run(Command command)
    {
        await Show.Tool<ILightSourceControlTool>().ExecuteAsync();
    }
}
