//
// Subtract.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Cuts a hole: a box, such as a doorway or window, any outline, or other solids. The solid keeps its name and the ids of its faces.</summary>
public sealed record SubtractRequest
{
    [Description("One corner of a box-shaped hole, in metres. Let it stick out of the wall a little on both sides. Needs max too.")]
    public Vector3? Min
    {
        get;
        init;
    }

    [Description("The opposite corner, in metres.")]
    public Vector3? Max
    {
        get;
        init;
    }

    [Description("Instead of min and max, for a hole of any shape: the corners of its outline in order, all in one plane, for example on the surface to cut into. Taken as they are, without the grid. Needs by too.")]
    public IReadOnlyList<Vector3>? Points
    {
        get;
        init;
    }

    [Description("With points: how far and where to the outline is pulled through the solid, in metres. [0, -2, 0] goes 2 m down.")]
    public Vector3? By
    {
        get;
        init;
    }

    [Description("With points that are the four corners of a rectangle, for an even hole that fills it: how many corners it has, 1 to 128. 1 is a circle, 2 a lens. See create_prism.")]
    public int? Corners
    {
        get;
        init;
    }

    [Description("Instead of a box or an outline: names or ids of solids to take away. They are deleted afterwards, unless keep is true.")]
    public IReadOnlyList<string>? With
    {
        get;
        init;
    }

    [Description("For \"with\": leaves the solids that were taken away where they are, as objects of their own.")]
    public bool Keep
    {
        get;
        init;
    }

    [Description("What to cut: names or ids. Everything the hole touches when left out.")]
    public IReadOnlyList<string>? Objects
    {
        get;
        init;
    }

    [Description("For min and max: turns the hole about a vertical line through its middle, counter-clockwise seen from above. For walls that are not along an axis.")]
    public float Degrees
    {
        get;
        init;
    }

    [Description("Material of the cut surfaces. The solid's most common one when left out.")]
    public string? Material
    {
        get;
        init;
    }
}

public sealed class Subtract(ISolidCombiner combiner) : LevelOperation<SubtractRequest>
{
    public override string Name => "subtract";

    public override string Description =>
        "Cuts a hole, a box from min to max, any outline from points and by, or the shape of other solids with \"with\", through everything it touches or through the solids named. A wall stays one object with a hole in it, however often it is cut.";

    protected override void Execute(SubtractRequest request, IEditContext context)
    {
        var document = context.Document;
        var cutters = request.With == null ? [] : context.FindSolids(request.With);
        List<(Solid Shape, Pose Pose, LevelBounds Around)> holes;
        if (cutters.Count == 0)
        {
            var hole = HoleOf(request, context);
            holes = [(hole, Pose.Identity, hole.Bounds()!.Value)];
        }
        else
        {
            if (request is not { Min: null, Max: null, Points: null, By: null, Corners: null, Degrees: 0 })
            {
                throw new LevelEditException("missing_parameter", "It is not clear what to cut out.", "Give a box, an outline or \"with\", and only one of them.");
            }

            holes = [.. cutters.Select(cutter => (context.ClosedSolidOf(cutter), document.PoseOf(cutter), document.BoundsOf(cutter)!.Value))];
        }

        var targets = request.Objects != null
            ? context.FindSolids(request.Objects)
            : document.Objects().Where(entity => document.KindOf(entity) == LevelObjectKind.Solid && !document.IsHidden(entity)).Except(cutters).ToList();
        if (targets.Intersect(cutters).ToList() is [var both, ..])
        {
            throw new LevelEditException("same_object", $"{document.NameOf(both)} cannot be cut with itself.", "Name what to cut in \"objects\" and what to take away in \"with\".");
        }

        var cut = false;
        foreach (var entity in targets)
        {
            var bounds = document.BoundsOf(entity)!.Value;
            var near = holes.Where(hole => bounds.Overlaps(hole.Around)).Select(hole => (hole.Shape, hole.Pose)).ToList();
            cut |= near.Count > 0 && Cut(context, entity, near, request.Material);
        }

        // A door that stands where its doorway is cut is the usual case, so the copies in the way are only told about.
        var copies = request.Objects != null ? [] : document.Objects().Where(entity => document.KindOf(entity) is LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Repeat
            && !document.IsHidden(entity) && document.PiecesOf(entity).Any(piece => !piece.IsPoint && piece.Bounds() is { } box && holes.Exists(hole => box.Overlaps(hole.Around)))).ToList();
        if (cut && copies.Count > 0)
        {
            context.Warn($"{string.Join(", ", copies.Take(5).Select(document.NameOf))}{(copies.Count > 5 ? $" and {copies.Count - 5} more" : "")} {(copies.Count == 1 ? "is" : "are")} in the way but not cut, because copies of prefabs, what has grown and what a repeat shows are not changed here.");
        }

        if (!cut && copies.Count > 0)
        {
            throw LevelPrefabs.RefuseInside(document, copies[0]);
        }

        if (!cut)
        {
            throw new LevelEditException("misses", cutters.Count == 0 ? "The hole does not reach into any of these solids." : "What should be taken away does not reach into any of these solids.",
                "Check where it is with the description or a rendered view.");
        }

        if (!request.Keep && cutters.Count > 0)
        {
            context.DeleteJointsOf(cutters);
            foreach (var cutter in cutters)
            {
                context.Delete(cutter);
            }
        }
    }

    /// <summary>What to take away, in the world.</summary>
    private static Solid HoleOf(SubtractRequest request, IEditContext context)
    {
        if (request is { Points: { } points, By: { } by, Min: null, Max: null, Degrees: 0 })
        {
            return PulledOutline.Of(points, by, request.Corners).ToSolid("");
        }

        if (request is not { Min: { } min, Max: { } max, Points: null, By: null, Corners: null })
        {
            throw new LevelEditException("missing_parameter", "It is not clear what to cut out.",
                "Give either min and max, for a box, points and by, for any other outline, or with, for other solids. degrees only goes with min and max, and corners only with points.");
        }

        var box = context.SnapBox(min, max);
        var hole = SolidShapes.Box(box, "");
        if (request.Degrees == 0)
        {
            return hole;
        }

        var turn = Pose.About(LevelAxis.Y, request.Degrees);
        Double3 middle = box.Center;
        return hole.WithPositions(vertex => (Pose.Rotate(turn, vertex.Position - middle) + middle).ToVector3());
    }

    private bool Cut(IEditContext context, Entity entity, IReadOnlyList<(Solid Shape, Pose Pose)> holes, string? material)
    {
        var document = context.Document;
        var name = document.NameOf(entity);
        var pose = document.PoseOf(entity);
        var before = context.SolidOf(entity);
        SolidCombination left;
        try
        {
            left = combiner.Combine(before, [.. holes.Select(hole => hole.Shape.SeenFrom(pose, hole.Pose))], SolidCombining.Subtract, material);
        }
        catch (LevelEditException e)
        {
            throw new LevelEditException(e.Code, $"{name} cannot be cut here. {e.Message}", e.Hint);
        }

        if (left.Missed)
        {
            return false; // Nothing is inside: only the boxes around them overlapped.
        }

        if (left.Parts.IsEmpty)
        {
            context.Warn($"{name} was completely inside the hole and is deleted.");
            context.Delete(entity);
            return true;
        }

        if (!before.Topology.IsClosed)
        {
            context.Warn($"{name} was not closed before the cut, so the hole may lack walls.");
        }

        var others = context.SetParts(entity, before, left.Parts);
        if (others.Count > 0)
        {
            context.Warn($"The hole cut {name} into {others.Count + 1} separate parts. The largest is still called {name}; the others are {string.Join(", ", others)}.");
        }

        return true;
    }
}
