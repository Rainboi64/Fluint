using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.API;

namespace Fluint.SDK.Commands.Base;

[Command("shading-mode", "Sets flat or smooth shading on every mesh in the scene.", Access = CommandAccess.Write)]
public class ShadingModeCommand : Command<ShadingModeCommand.Arguments>
{
    private readonly IGeometrySystem _system;

    public ShadingModeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public override CommandResult Run(Arguments arguments)
    {
        var count = 0;

        foreach (var mesh in _system.Meshes)
        {
            mesh.ShadingMode = arguments.Mode;
            count++;
        }

        return CommandResult.Ok(
            new { shading_mode = CommandNaming.ToSnakeCase(arguments.Mode.ToString()), meshes = count },
            $"Shading mode: {arguments.Mode}");
    }

    public sealed class Arguments
    {
        [Parameter("'flat' gives every face one colour; 'smooth' blends across faces.")]
        public required ShadingMode Mode
        {
            get;
            init;
        }
    }
}
