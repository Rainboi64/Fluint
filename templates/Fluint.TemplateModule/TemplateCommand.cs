using Fluint.Layer.Commands;

namespace Fluint.TemplateModule;

/// <summary>An example command. Type "template-command Sam" in the Fluint console.</summary>
/// <remarks>
///     Any other module class works the same way: implement a module interface from Fluint.Layer (IJob, IImporter,
///     a service interface ...) and ask for what you need in the constructor.
/// </remarks>
[Command("template-command", "Greets somebody.", Access = CommandAccess.Read)]
public class TemplateCommand : Command<TemplateCommand.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        return CommandResult.Text($"Hello, {arguments.Name}!");
    }

    public sealed class Arguments
    {
        [Parameter("Who to greet.")]
        public string Name
        {
            get;
            init;
        } = "world";
    }
}
