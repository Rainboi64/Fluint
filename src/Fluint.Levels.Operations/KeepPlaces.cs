//
// KeepPlaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;

namespace Fluint.Levels.Operations;

/// <summary>Makes the places that loose things have now in a run their places in the level.</summary>
public sealed record KeepPlacesRequest
{
    [Description("Names or ids of loose things; \"@selection\" for what is selected. All that are loose when left out.")]
    public IReadOnlyList<string>? Objects
    {
        get;
        init;
    }
}

public sealed class KeepPlaces : LevelOperation<KeepPlacesRequest>
{
    public override string Name => "keep_places";

    public override string Description =>
        "Writes where loose things lie at this moment of a run into the level. What joints move is left as it is. machine-keep does this and ends the run.";

    protected override void Execute(KeepPlacesRequest request, IEditContext context)
    {
        var (document, motion) = (context.Document, context.Document.Motion);
        if (motion.State == MotionState.Stopped)
        {
            throw new LevelEditException("not_running", "Nothing has moved, because the level does not run.", "Use machine-play or machine-run first.");
        }

        var wanted = request.Objects == null ? null : context.FindMembers(request.Objects).ToHashSet();
        var parts = motion.Parts.Where(part => part.IsLoose && (wanted == null || part.Objects.Any(wanted.Contains))).ToList();
        if (parts.Count == 0)
        {
            throw new LevelEditException("nothing_loose", request.Objects == null ? "Nothing here is loose." : $"Nothing in {string.Join(", ", request.Objects)} is loose.", "set_loose marks what falls.");
        }

        foreach (var part in parts.Where(part => part.Motion != RigidMotion.None))
        {
            var objects = part.Objects.Where(entity => document.Registry.TryGetEntity(document.IdOf(entity), out _)).ToList();
            var ends = new JointEnds(context, objects, part.Motion.Moved);
            foreach (var entity in objects)
            {
                context.Place(entity, part.Motion.Moved(document.PoseOf(entity)), objects);
            }

            ends.Keep();
        }
    }
}
