//
// CloseSolid.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Puts faces where the surface of a solid is open.</summary>
public sealed record CloseSolidRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The material of the new faces. The most common one beside the opening when left out.")]
    public string? Material
    {
        get;
        init;
    }
}

public sealed class CloseSolid : LevelOperation<CloseSolidRequest>
{
    public override string Name => "close_solid";

    public override string Description =>
        "Closes solids whose surface is open somewhere, for example after delete_faces, with one new face for each opening. An opening has to be flat, or have at most four corners. " +
        "This is not for doors and windows: a wall with such a hole is closed already.";

    protected override void Execute(CloseSolidRequest request, IEditContext context)
    {
        var hasClosed = false;
        foreach (var entity in context.FindSolids(request.Objects))
        {
            var solid = context.SolidOf(entity);
            if (!solid.Topology.OpenEdges.IsEmpty)
            {
                hasClosed = true;
                context.Set(entity, new SolidShape(SolidRepairs.Close(solid, request.Material, context.Document.NameOf(entity))));
            }
        }

        if (!hasClosed)
        {
            throw new LevelEditException("nothing_to_do", "Nothing is open here.");
        }
    }
}
