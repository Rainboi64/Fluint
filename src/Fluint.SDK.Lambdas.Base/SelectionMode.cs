using System;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

[Module("Selection Mode", "Sets geometry selection mode: vertex, edge, or face",
    "selection-mode <vertex|edge|face>")]
public class SelectionModeCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public SelectionModeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "selection-mode";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: selection-mode <vertex|edge|face>");

        _system.SelectionMode = args[0].ToLower() switch
        {
            "vertex" or "v" => SelectionMode.Vertex,
            "edge"   or "e" => SelectionMode.Edge,
            "face"   or "f" => SelectionMode.Face,
            _ => throw new ArgumentException($"unknown mode '{args[0]}' — use vertex, edge, or face")
        };

        return new LambdaObject($"Selection mode: {_system.SelectionMode}", LambdaStatus.Success);
    }
}
