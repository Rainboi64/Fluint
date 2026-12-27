//
// Paint.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>One stroke with the brush.</summary>
public sealed record PaintRequest
{
    [Description("The prefab to paint with: \"tree\" is prefabs/tree.prefab.")]
    public required string Prefab
    {
        get;
        init;
    }

    [Description("The stroke, as points in the world. One for a single copy, otherwise a line from the first to the last.")]
    public required IReadOnlyList<Vector3> Points
    {
        get;
        init;
    }

    [Description("Names or ids of what to paint on; every point goes to the nearest place there. Left out: whatever the points touch, other than copies of the same prefab.")]
    public IReadOnlyList<string>? On
    {
        get;
        init;
    }

    [Description("How far apart copies are, in metres.")]
    public float Spacing
    {
        get;
        init;
    } = 2;

    [Description("How wide the stroke is, in metres. 0 puts everything exactly on it.")]
    public float Width
    {
        get;
        init;
    }

    [Description("0 puts copies in straight rows, 1 anywhere.")]
    public float Chance
    {
        get;
        init;
    }

    [Description("Everything stands straight up. Otherwise it leans the way the surface does, also on walls and ceilings.")]
    public bool Upright
    {
        get;
        init;
    }

    [Description("For chance: another number puts everything elsewhere. Follows from where the stroke begins when left out.")]
    public int? Seed
    {
        get;
        init;
    }

    [Description("Name or id of the group to put everything in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class Paint(IPrefabs prefabs, IStrokes strokes) : LevelOperation<PaintRequest>
{
    public override string Name => "paint";

    public override string Description =>
        "Paints copies of a prefab along a stroke, on whatever is there, the same way as the brush of the editor. Each is a linked copy like those of place_copy, which is better for one thing at an exact place.";

    protected override void Execute(PaintRequest request, IEditContext context)
    {
        var path = LevelFiles.PrefabPathFor(request.Prefab);
        prefabs.Require(context.Document, path);

        // Not on the grid: a stroke is on a surface, and that is seldom there.
        var stroke = new Stroke(new Brush(path, request.Spacing, request.Width, request.Chance, request.Upright), [.. request.Points])
        {
            On = request.On == null ? null : [.. context.FindAll(request.On).Select(context.Document.IdOf)], Seed = request.Seed
        };
        foreach (var pose in strokes.Plan(context.Document, stroke))
        {
            var entity = context.Create(null, LevelFiles.PrefabNameOf(path));
            context.Set(entity, pose);
            context.Set(entity, new PrefabLink(path));
            context.PutInGroup(entity, request.Group);
        }
    }
}
