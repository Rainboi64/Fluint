//
// TurnOut.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Makes the faces of solids look where they are meant to look.</summary>
public sealed record TurnOutRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }
}

public sealed class TurnOut : LevelOperation<TurnOutRequest>
{
    public override string Name => "turn_out";

    public override string Description =>
        "Repairs solids that are inside out, or where some faces are: all look outwards then, or inwards in a solid that is meant to be seen from inside. " +
        "What is right stays as it is. To see a right one from the other side, use flip.";

    protected override void Execute(TurnOutRequest request, IEditContext context)
    {
        var hasTurned = false;
        foreach (var entity in context.FindSolids(request.Objects))
        {
            var solid = context.SolidOf(entity);
            var turned = SolidRepairs.TurnOut(solid, context.Document.NameOf(entity));
            if (!ReferenceEquals(turned, solid))
            {
                hasTurned = true;
                context.Set(entity, new SolidShape(turned));
            }
        }

        if (!hasTurned)
        {
            throw new LevelEditException("nothing_to_do", "All faces look where they should already.", "Use flip to see a solid from the other side.");
        }
    }
}
