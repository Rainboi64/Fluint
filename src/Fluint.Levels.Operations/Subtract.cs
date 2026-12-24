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

namespace Fluint.Levels.Operations;

/// <summary>Cuts a box-shaped hole, such as a doorway or window. The solid keeps its name and the ids of its faces.</summary>
public sealed record SubtractRequest
{
    [Description("One corner of the hole, in metres. Let it stick out of the wall a little on both sides.")]
    public required Vector3 Min
    {
        get;
        init;
    }

    [Description("The opposite corner, in metres.")]
    public required Vector3 Max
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

    [Description("Turns the hole about a vertical line through its middle, counter-clockwise seen from above. For walls that are not along an axis.")]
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

public sealed class Subtract(ISolidSubtractor subtractor) : LevelOperation<SubtractRequest>
{
    public override string Name => "subtract";

    public override string Description =>
        "Cuts a box-shaped hole, such as a doorway or window, through everything it touches or through the solids named. A wall stays one object with a hole in it, however often it is cut.";

    protected override void Execute(SubtractRequest request, IEditContext context)
    {
        var document = context.Document;
        var hole = context.SnapBox(request.Min, request.Max);
        var targets = request.Objects != null
            ? context.FindSolids(request.Objects)
            : document.Objects().Where(entity => document.KindOf(entity) == LevelObjectKind.Solid && !document.IsHidden(entity)).ToList();

        // A plane for every side, facing out of the hole.
        var turn = Pose.About(LevelAxis.Y, request.Degrees);
        Double3 middle = hole.Center;
        var sides = Enum.GetValues<LevelDirection>().Select(side => SolidPlane.FromPointNormal(
            Turned(side is LevelDirection.East or LevelDirection.Up or LevelDirection.South ? hole.Max : hole.Min),
            request.Degrees == 0 ? side.ToVector() : Pose.Rotate(turn, side.ToVector()))).ToList();
        var around = LevelBounds.Around(hole.Corners().Select(corner => Turned(corner).ToVector3()))!.Value;

        var cut = false;
        foreach (var entity in targets)
        {
            cut |= document.BoundsOf(entity)!.Value.Overlaps(around) && Cut(context, entity, sides, request.Material);
        }

        // A door that stands where its doorway is cut is the usual case, so the copies in the way are only told about.
        var copies = request.Objects != null ? [] : document.Objects().Where(entity => document.KindOf(entity) is LevelObjectKind.Copy or LevelObjectKind.Living
            && !document.IsHidden(entity) && document.PiecesOf(entity).Any(piece => piece.Solid != null && piece.Bounds() is { } box && box.Overlaps(around))).ToList();
        if (cut && copies.Count > 0)
        {
            context.Warn($"{string.Join(", ", copies.Take(5).Select(document.NameOf))}{(copies.Count > 5 ? $" and {copies.Count - 5} more" : "")} {(copies.Count == 1 ? "is" : "are")} in the way but not cut, because copies of prefabs and what has grown are not changed here.");
        }

        if (!cut && copies.Count > 0)
        {
            throw LevelPrefabs.RefuseInside(document, copies[0]);
        }

        if (!cut)
        {
            throw new LevelEditException("misses", "The box does not reach into any of these solids.",
                "Check min and max with the description or a rendered view.");
        }

        Double3 Turned(Vector3 corner)
        {
            return request.Degrees == 0 ? corner : Pose.Rotate(turn, corner - middle) + middle;
        }
    }

    private bool Cut(IEditContext context, Entity entity, List<SolidPlane> worldSides, string? material)
    {
        var document = context.Document;
        var name = document.NameOf(entity);
        var pose = document.PoseOf(entity);
        var before = context.SolidOf(entity);
        var sides = worldSides.ConvertAll(side =>
            SolidPlane.FromPointNormal(pose.ToLocal(side.Normal * side.Distance), pose.DirectionToLocal(side.Normal)));
        SolidDifference left;
        try
        {
            left = subtractor.Subtract(before, sides, material);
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
