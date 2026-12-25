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

/// <summary>Cuts a hole: a box, such as a doorway or window, or any outline. The solid keeps its name and the ids of its faces.</summary>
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

    [Description("What to cut: names or ids. Everything the box touches when left out.")]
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

public sealed class Subtract(ISolidSubtractor subtractor, ISolidTriangulator triangulator) : LevelOperation<SubtractRequest>
{
    public override string Name => "subtract";

    public override string Description =>
        "Cuts a hole, a box from min to max or any outline from points and by, through everything it touches or through the solids named. A wall stays one object with a hole in it, however often it is cut.";

    protected override void Execute(SubtractRequest request, IEditContext context)
    {
        var document = context.Document;
        var targets = request.Objects != null
            ? context.FindSolids(request.Objects)
            : document.Objects().Where(entity => document.KindOf(entity) == LevelObjectKind.Solid && !document.IsHidden(entity)).ToList();

        var (parts, around) = HoleOf(request, context);
        var cut = false;
        foreach (var entity in targets)
        {
            cut |= document.BoundsOf(entity)!.Value.Overlaps(around) && Cut(context, entity, parts, request.Material);
        }

        // A door that stands where its doorway is cut is the usual case, so the copies in the way are only told about.
        var copies = request.Objects != null ? [] : document.Objects().Where(entity => document.KindOf(entity) is LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Repeat
            && !document.IsHidden(entity) && document.PiecesOf(entity).Any(piece => !piece.IsPoint && piece.Bounds() is { } box && box.Overlaps(around))).ToList();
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
            throw new LevelEditException("misses", "The hole does not reach into any of these solids.",
                "Check where it is with the description or a rendered view.");
        }
    }

    /// <summary>What to take away, as convex parts in the world, and the box around it.</summary>
    private (IReadOnlyList<IReadOnlyList<SolidPlane>> Parts, LevelBounds Around) HoleOf(SubtractRequest request, IEditContext context)
    {
        if (request is { Points: { } points, By: { } by, Min: null, Max: null, Degrees: 0 })
        {
            var outline = PulledOutline.Of(points, by, request.Corners);
            return (outline.ToConvexParts(triangulator), outline.Bounds());
        }

        if (request is not { Min: { } min, Max: { } max, Points: null, By: null, Corners: null })
        {
            throw new LevelEditException("missing_parameter", "It is not clear what to cut out.",
                "Give either min and max, for a box, or points and by, for any other outline. degrees only goes with min and max, and corners only with points.");
        }

        // A plane for every side, facing out of the hole.
        var hole = context.SnapBox(min, max);
        var turn = Pose.About(LevelAxis.Y, request.Degrees);
        Double3 middle = hole.Center;
        var sides = Enum.GetValues<LevelDirection>().Select(side => SolidPlane.FromPointNormal(
            Turned(side is LevelDirection.East or LevelDirection.Up or LevelDirection.South ? hole.Max : hole.Min),
            request.Degrees == 0 ? side.ToVector() : Pose.Rotate(turn, side.ToVector()))).ToList();
        return ([sides], LevelBounds.Around(hole.Corners().Select(corner => Turned(corner).ToVector3()))!.Value);

        Double3 Turned(Vector3 corner)
        {
            return request.Degrees == 0 ? corner : Pose.Rotate(turn, corner - middle) + middle;
        }
    }

    private bool Cut(IEditContext context, Entity entity, IReadOnlyList<IReadOnlyList<SolidPlane>> worldParts, string? material)
    {
        var document = context.Document;
        var name = document.NameOf(entity);
        var pose = document.PoseOf(entity);
        var before = context.SolidOf(entity);
        IReadOnlyList<IReadOnlyList<SolidPlane>> parts = [.. worldParts.Select(IReadOnlyList<SolidPlane> (sides) => [.. sides.Select(side =>
            SolidPlane.FromPointNormal(pose.ToLocal(side.Normal * side.Distance), pose.DirectionToLocal(side.Normal)))])];
        SolidDifference left;
        try
        {
            left = subtractor.Subtract(before, parts, material);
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

        var others = new List<string>();
        foreach (var part in left.Parts.Skip(1))
        {
            var other = context.Copy(entity, context.FreeName($"{name}.part-{others.Count + 2}"));
            context.SetCutShape(other, before, part);
            others.Add(document.NameOf(other));
        }

        context.SetCutShape(entity, before, left.Parts[0]);
        if (others.Count > 0)
        {
            context.Warn($"The hole cut {name} into {others.Count + 1} separate parts. The largest is still called {name}; the others are {string.Join(", ", others)}.");
        }

        return true;
    }
}
