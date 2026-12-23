using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;

namespace Fluint.SDK.Commands.Base;

[Command("selection-mode", "Chooses what a click selects in edit mode: vertices, edges or faces.",
    Access = CommandAccess.Write)]
public class SelectionModeCommand : Command<SelectionModeCommand.Arguments>
{
    private readonly IGeometrySystem _system;

    public SelectionModeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public override CommandResult Run(Arguments arguments)
    {
        _system.SelectionMode = arguments.Mode;

        return CommandResult.Ok(
            new { selection_mode = CommandNaming.ToSnakeCase(_system.SelectionMode.ToString()) },
            $"Selection mode: {_system.SelectionMode}");
    }

    public sealed class Arguments
    {
        [Parameter("What a click selects.")]
        public required SelectionMode Mode
        {
            get;
            init;
        }
    }
}
