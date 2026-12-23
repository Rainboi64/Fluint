//
// CreateLayer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>A named set of objects that can be hidden together.</summary>
public sealed record CreateLayerRequest
{
    [Description("The layer's name.")]
    public required string Name
    {
        get;
        init;
    }
}

public sealed class CreateLayer : LevelOperation<CreateLayerRequest>
{
    public override string Name => "create_layer";

    public override string Description =>
        "Creates a layer: a named set of objects, across groups, that can be hidden together. Put objects on it with arrange.";

    protected override void Execute(CreateLayerRequest request, IEditContext context)
    {
        var layer = context.Create(request.Name, "layer");
        context.Set(layer, new LayerMarker());
        context.Remove<OnLayer>(layer);
    }
}
