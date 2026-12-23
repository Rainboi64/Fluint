//
// Clip.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Which part of a clipped solid remains.</summary>
public enum ClipKeep
{
    Both,

    /// <summary>The side the plane's normal points to.</summary>
    Front,
    Back
}

/// <summary>Cuts solids with a plane and closes the cut.</summary>
public sealed record ClipRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("A point on the plane, in metres.")]
    public required Vector3 Point
    {
        get;
        init;
    }

    [Description("The direction the plane faces; its front is on that side. [1, 0, 0] is a plane across the east-west axis.")]
    public required Vector3 Normal
    {
        get;
        init;
    }

    [Description("\"both\" makes two solids, \"front\" or \"back\" deletes the other side.")]
    public ClipKeep Keep
    {
        get;
        init;
    } = ClipKeep.Both;

    [Description("Material of the cut. The solid's most common one when left out.")]
    public string? Material
    {
        get;
        init;
    }
}

public sealed class Clip(ISolidSplitter splitter) : LevelOperation<ClipRequest>
{
    public override string Name => "clip";

    public override string Description =>
        "Cuts solids along a plane, like a saw. Keep both parts as separate solids, or only one of them.";

    protected override void Execute(ClipRequest request, IEditContext context)
    {
        if (request.Normal.Length() < 1e-6f)
        {
            throw new LevelEditException("no_direction", "normal is [0, 0, 0].", "Use the direction the plane faces, like [1, 0, 0].");
        }

        var document = context.Document;
        var hit = false;
        foreach (var entity in context.FindSolids(request.Objects))
        {
            var pose = document.PoseOf(entity);
            var solid = context.SolidOf(entity);
            var plane = SolidPlane.FromPointNormal(pose.ToLocal(context.Snap(request.Point)), pose.DirectionToLocal(request.Normal));
            var parts = splitter.SplitChecked(solid, plane, request.Material, document.NameOf(entity));
            var kept = request.Keep == ClipKeep.Back ? parts.Back : parts.Front;
            if (request.Keep != ClipKeep.Both)
            {
                hit = true;
                if (kept == null)
                {
                    context.Warn($"{document.NameOf(entity)} was completely on the other side and is deleted.");
                    context.Delete(entity);
                }
                else if (!ReferenceEquals(kept, solid))
                {
                    context.SetCutShape(entity, solid, kept);
                }
            }
            else if (parts is { Front: { } front, Back: { } back })
            {
                hit = true;
                var other = context.Copy(entity, context.FreeName(document.NameOf(entity)));
                context.SetCutShape(other, solid, back);
                context.SetCutShape(entity, solid, front);
            }
        }

        if (!hit)
        {
            throw new LevelEditException("misses", "The plane does not pass through any of these solids.",
                document.BoundsOf(context.FindSolids(request.Objects)[0]) is { } box
                    ? FormattableString.Invariant($"The first one reaches from [{box.Min.X:0.####}, {box.Min.Y:0.####}, {box.Min.Z:0.####}] to [{box.Max.X:0.####}, {box.Max.Y:0.####}, {box.Max.Z:0.####}].")
                    : null);
        }
    }
}
