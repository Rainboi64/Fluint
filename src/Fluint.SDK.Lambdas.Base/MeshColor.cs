using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

[Module("Mesh Color", "Set the base color of all meshes",
    "mesh-color <r> <g> <b>")]
public class MeshColorCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public MeshColorCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "mesh-color";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 3)
            return LambdaObject.Error("usage: mesh-color <r> <g> <b>  (values 0–1)");

        if (!float.TryParse(args[0], out var r) ||
            !float.TryParse(args[1], out var g) ||
            !float.TryParse(args[2], out var b))
            return LambdaObject.Error("r, g, b must be float values between 0 and 1");

        var color = new Vector4(r, g, b, 1.0f);
        foreach (var mesh in _system.Meshes)
            mesh.BaseColor = color;

        return new LambdaObject($"Mesh color set to ({r:F2}, {g:F2}, {b:F2})", LambdaStatus.Success);
    }
}
