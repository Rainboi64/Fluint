//
// Subtract.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Cuts a box-shaped hole, such as a doorway or window. A solid that is cut becomes several, so that all of them stay simple.</summary>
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

    [Description("Material of the cut surfaces. The solid's most common one when left out.")]
    public string? Material
    {
        get;
        init;
    }
}

public sealed class Subtract(ISolidSplitter splitter) : LevelOperation<SubtractRequest>
{
    public override string Name => "subtract";

    public override string Description =>
        "Cuts a box-shaped hole, such as a doorway or window, through everything it touches or through the solids named.";

    protected override void Execute(SubtractRequest request, IEditContext context)
    {
        var document = context.Document;
        var hole = context.SnapBox(request.Min, request.Max);
        var targets = request.Objects != null
            ? context.FindSolids(request.Objects)
            : document.Objects().Where(entity => document.KindOf(entity) == LevelObjectKind.Solid && !document.IsHidden(entity)).ToList();

        var cut = false;
        foreach (var entity in targets)
        {
            cut |= document.BoundsOf(entity)!.Value.Overlaps(hole) && Cut(context, entity, hole, request.Material);
        }

        if (!cut)
        {
            throw new LevelEditException("misses", "The box does not reach into any of these solids.",
                "Check min and max with the description or a rendered view.");
        }
    }

    // Saw off what is outside of the hole, one side after the other. What remains at the end is inside the hole. The
    // east and west sides go first, so a doorway leaves two full-height pieces and one above the door.
    private bool Cut(IEditContext context, Entity entity, LevelBounds hole, string? material)
    {
        var pose = context.Document.PoseOf(entity);
        var rest = context.SolidOf(entity);
        var pieces = new List<Solid>();
        foreach (var side in (LevelDirection[])[LevelDirection.West, LevelDirection.East, LevelDirection.North, LevelDirection.South, LevelDirection.Down, LevelDirection.Up])
        {
            Double3 corner = side is LevelDirection.East or LevelDirection.Up or LevelDirection.South ? hole.Max : hole.Min;
            var plane = SolidPlane.FromPointNormal(pose.ToLocal(corner), pose.DirectionToLocal(side.ToVector()));
            var parts = splitter.SplitChecked(rest, plane, material, context.Document.NameOf(entity));
            if (parts.Back == null)
            {
                return false; // Nothing is inside: only the boxes around them overlapped.
            }

            if (parts.Front != null)
            {
                pieces.Add(parts.Front);
            }

            rest = parts.Back;
        }

        var name = context.Document.NameOf(entity);
        if (pieces.Count == 0)
        {
            context.Warn($"{name} was completely inside the hole and is deleted.");
            context.Delete(entity);
            return true;
        }

        context.Set(entity, new SolidShape(pieces[0]));
        foreach (var piece in pieces.Skip(1))
        {
            context.Set(context.Copy(entity, context.FreeName(name)), new SolidShape(piece));
        }

        return true;
    }
}
