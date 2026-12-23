//
// Flip.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Turns solids inside out, so that they are seen from the other side: a box becomes a sealed room.</summary>
public sealed record FlipRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }
}

public sealed class Flip : LevelOperation<FlipRequest>
{
    public override string Name => "flip";

    public override string Description =>
        "Turns solids inside out. A flipped box is a sealed room or sky box that is seen from inside.";

    protected override void Execute(FlipRequest request, IEditContext context)
    {
        foreach (var entity in context.FindSolids(request.Objects))
        {
            context.Set(entity, new SolidShape(context.SolidOf(entity).Flipped()));
        }
    }
}
