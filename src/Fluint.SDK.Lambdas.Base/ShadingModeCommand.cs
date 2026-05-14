using System;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

[Module("Shading Mode", "Set flat or smooth shading on all meshes",
    "shading-mode <flat|smooth>")]
public class ShadingModeCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public ShadingModeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "shading-mode";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: shading-mode <flat|smooth>");

        var mode = args[0].ToLower() switch
        {
            "flat"   or "f" => ShadingMode.Flat,
            "smooth" or "s" => ShadingMode.Smooth,
            _ => throw new ArgumentException($"unknown mode '{args[0]}' — use flat or smooth")
        };

        foreach (var mesh in _system.Meshes)
            mesh.ShadingMode = mode;

        return new LambdaObject($"Shading mode: {mode}", LambdaStatus.Success);
    }
}
