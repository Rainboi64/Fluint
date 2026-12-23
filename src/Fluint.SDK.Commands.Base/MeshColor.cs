using System.Globalization;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.SDK.Commands.Base;

[Command("mesh-color", "Sets the base colour of every mesh in the scene.", Access = CommandAccess.Write)]
public class MeshColorCommand : Command<MeshColorCommand.Arguments>
{
    private readonly IGeometrySystem _system;

    public MeshColorCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public override CommandResult Run(Arguments arguments)
    {
        var color = new Vector4(arguments.R, arguments.G, arguments.B, 1.0f);
        var count = 0;

        foreach (var mesh in _system.Meshes)
        {
            mesh.BaseColor = color;
            count++;
        }

        return CommandResult.Ok(
            new { r = arguments.R, g = arguments.G, b = arguments.B, meshes = count },
            string.Create(CultureInfo.InvariantCulture,
                $"Mesh color set to ({arguments.R:F2}, {arguments.G:F2}, {arguments.B:F2})"));
    }

    public sealed class Arguments
    {
        [Parameter("Red, from 0 to 1.", Minimum = 0, Maximum = 1)]
        public required float R
        {
            get;
            init;
        }

        [Parameter("Green, from 0 to 1.", Minimum = 0, Maximum = 1)]
        public required float G
        {
            get;
            init;
        }

        [Parameter("Blue, from 0 to 1.", Minimum = 0, Maximum = 1)]
        public required float B
        {
            get;
            init;
        }
    }
}
