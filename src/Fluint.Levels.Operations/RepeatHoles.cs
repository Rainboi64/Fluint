//
// RepeatHoles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Cuts a hole that a solid has into it several times more.</summary>
public sealed class RepeatHoles(ISolidCombiner combiner) : LevelOperation<RepeatHolesRequest>
{
    private const int Most = 500;

    // Two sides that lie exactly in each other are a matter of rounding. So a hole begins a little above the surface.
    private const double Above = 0.002;

    public override string Name => "repeat_holes";

    public override string Description =>
        "Cuts a hole that a solid already has into the same solid again: in a row, in a grid, around an axis, or mirrored. For screw holes, windows and ventilation slots. It is done once: the new holes do not follow the first one afterwards.";

    protected override void Execute(RepeatHolesRequest request, IEditContext context)
    {
        var document = context.Document;
        var entity = context.Find(request.Object);
        var (name, solid, pose) = (document.NameOf(entity), context.SolidOf(entity), document.PoseOf(entity));
        var face = context.FindFaces(entity, request.Faces)[0];
        var hole = SolidHole.Of(solid, face, out var problem) ?? throw new LevelEditException("no_hole", $"Face {face} of {name}: {problem}", "Name a wall of a hole that goes straight into a flat side, such as one that subtract has made. level-describe has the faces.");

        Double3[] outline = [.. hole.Outline.Select(pose.ToWorld)];
        var looks = pose.DirectionToWorld(hole.Looks).Normalized();
        var first = LevelBounds.Around(outline.Concat(outline.Select(corner => corner - looks * hole.Depth)).Select(corner => corner.ToVector3()))!.Value;
        var isTurned = request.Kind is RepeatKind.Around;
        var said = new RepeatNumbers(request.Kind, request.Count, request.CountY, request.CountZ, request.Step, request.Angle, null, null,
            request.At ?? (isTurned ? document.BoundsOf(entity)!.Value.Center : null), request.Axis ?? (isTurned ? looks.ToVector3() : null));
        var (frame, numbers) = Repeats.Choose(said, null, Pose.Identity, first);
        frame = numbers.Kind == RepeatKind.Grid ? frame with { Rotation = pose.Rotation } : frame;
        if (numbers.Total > Most)
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"That would be {numbers.Total:#,0} holes."), $"Use at most {Most} at once.");
        }

        var material = solid.Face(face).Material;
        var others = Enumerable.Range(1, (int)numbers.Total - 1).Select(i =>
        {
            Func<Double3, Double3> to = numbers.Kind == RepeatKind.Mirror ? point => Repeat.Reflect(frame, point) : numbers.PlaceOf(frame, i, first.Center).ToWorld;
            Double3[] there = [.. outline.Select(corner => pose.ToLocal(to(corner)))];
            return (Outline: there, By: pose.ToLocal(to(outline[0] - looks * hole.Depth)) - there[0]);
        }).ToList();

        // Most holes touch nothing else and are quick. Only the others need the one that can cut everything.
        var now = ClearHoles.Cut(solid, others, hole.IsThrough, material);
        var shapes = now.Left.ConvertAll(i =>
        {
            var (there, by) = others[i];
            var above = by.Normalized() * Above;
            return PulledOutline.Of([.. there.Select(corner => (corner - above).ToVector3())], (by + above * (hole.IsThrough ? 2 : 1)).ToVector3(), null).ToSolid("");
        });
        var result = now.Solid;
        if (shapes.Count > 0)
        {
            var left = Cut(result, shapes, material, name);
            if (left.Missed && shapes.Count == others.Count)
            {
                throw new LevelEditException("misses", $"All other holes would be beside {name}, or where it has a hole already.", "Change the distance, the axis or the angle.");
            }

            result = left.Parts.Length == 1 ? left.Parts[0]
                : throw new LevelEditException("falls_apart", left.Parts.IsEmpty ? $"Nothing would be left of {name}." : $"The holes would cut {name} into {left.Parts.Length} parts.", "Use fewer, or put them further apart.");
        }

        var box = solid.Bounds()!.Value;
        var beside = shapes.Count(shape => !box.Overlaps(shape.Bounds()!.Value));
        if (beside > 0)
        {
            context.Warn($"{beside} of the {numbers.Total} holes {(beside == 1 ? "is" : "are")} beside {name}.");
        }

        context.SetCutShape(entity, solid, result);
    }

    private SolidCombination Cut(Solid solid, IReadOnlyList<Solid> holes, string material, string name)
    {
        try
        {
            return combiner.Combine(solid, holes, SolidCombining.Subtract, material);
        }
        catch (LevelEditException e)
        {
            throw new LevelEditException(e.Code, $"{name} cannot be cut here. {e.Message}", e.Hint);
        }
    }
}
