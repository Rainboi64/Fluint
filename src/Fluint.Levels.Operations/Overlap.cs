//
// Overlap.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Leaves only what several solids share.</summary>
public sealed record OverlapRequest
{
    [Description("Names or ids of at least two solids. The first one becomes the result and keeps its name; the others are deleted, unless keep is true. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("Leaves all of them as they are and makes the result a new object.")]
    public bool Keep
    {
        get;
        init;
    }
}

public sealed class Overlap(ISolidCombiner combiner) : LevelOperation<OverlapRequest>
{
    public override string Name => "overlap";

    public override string Description =>
        "Leaves only the space that all of several solids share. Every face keeps the material of the solid it was on.";

    protected override void Execute(OverlapRequest request, IEditContext context)
    {
        var document = context.Document;
        var solids = context.FindSeveralSolids(request.Objects, "compare");
        var (first, others) = (solids[0], solids.Skip(1).ToList());
        var pose = document.PoseOf(first);
        var before = context.ClosedSolidOf(first);
        SolidCombination shared;
        try
        {
            shared = combiner.Combine(before, [.. others.Select(other => context.ClosedSolidOf(other).SeenFrom(pose, document.PoseOf(other)))], SolidCombining.Overlap);
        }
        catch (LevelEditException e) when (e.Code == "cannot_cut")
        {
            throw new LevelEditException("cannot_overlap", $"What {string.Join(" and ", solids.Take(3).Select(document.NameOf))} share is no solid shape. {e.Message}", e.Hint);
        }

        if (shared.Parts.IsEmpty)
        {
            throw new LevelEditException("misses", solids.Count == 2
                    ? $"{document.NameOf(first)} and {document.NameOf(others[0])} share no space."
                    : "There is no place that is inside of all of these solids.",
                "Move them until they overlap. Touching is not enough.");
        }

        if (request.Keep)
        {
            first = context.Copy(first, context.FreeName($"{document.NameOf(first)}.overlap"));
        }

        var name = document.NameOf(first);
        var parts = context.SetParts(first, before, shared.Parts);
        if (parts.Count > 0)
        {
            context.Warn($"They overlap in {parts.Count + 1} separate places. The largest is called {name}; the others are {string.Join(", ", parts)}.");
        }

        if (!request.Keep)
        {
            context.MergeInto(first, others);
        }
    }
}
