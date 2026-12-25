//
// Join.cs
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

/// <summary>Makes one solid of several.</summary>
public sealed record JoinRequest
{
    [Description("Names or ids of at least two solids that overlap or touch. The first one keeps its name, its place in groups and the ids of its faces. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }
}

public sealed class Join(ISolidCombiner combiner) : LevelOperation<JoinRequest>
{
    public override string Name => "join";

    public override string Description =>
        "Makes one solid of several that overlap or touch. The walls inside are gone, and faces that continue each other and look the same become one. Materials stay. To only keep things together, use group.";

    protected override void Execute(JoinRequest request, IEditContext context)
    {
        var document = context.Document;
        var solids = context.FindSeveralSolids(request.Objects, "join");
        var (first, others) = (solids[0], solids.Skip(1).ToList());
        var pose = document.PoseOf(first);
        var before = context.ClosedSolidOf(first);
        SolidCombination joined;
        try
        {
            joined = combiner.Combine(before, [.. others.Select(other => context.ClosedSolidOf(other).SeenFrom(pose, document.PoseOf(other)))], SolidCombining.Join);
        }
        catch (LevelEditException e) when (e.Code == "cannot_cut")
        {
            throw new LevelEditException("cannot_join", $"{string.Join(" and ", solids.Take(3).Select(document.NameOf))}{(solids.Count > 3 ? $" and {solids.Count - 3} more" : "")} cannot be joined like this. {e.Message}", e.Hint);
        }

        if (!joined.Apart.IsEmpty)
        {
            var names = joined.Apart.Select(index => document.NameOf(others[index])).ToList();
            throw new LevelEditException("apart",
                $"{string.Join(", ", names.Take(5))}{(names.Count > 5 ? $" and {names.Count - 5} more" : "")} {(names.Count == 1 ? "does" : "do")} not touch {document.NameOf(first)} with a side, so they cannot be one solid.",
                "Move them until they touch or overlap, or use group to only keep them together.");
        }

        context.SetCutShape(first, before, joined.Parts[0]);
        context.MergeInto(first, others);
    }
}
