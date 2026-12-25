//
// ChangePiece.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Changes pieces of a living object by hand. Whatever is left out still grows.</summary>
public sealed record ChangePieceRequest
{
    [Description("Name or id of the living object.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Names of its pieces, for example [\"branch 3/branch 1\"].")]
    public required IReadOnlyList<string> Pieces
    {
        get;
        init;
    }

    [Description("Where it is instead, in metres in this level: the middle of its underside. Only for a single piece.")]
    public Vector3? Position
    {
        get;
        init;
    }

    [Description("How it is turned instead, in degrees about the X, Y and Z axis of the level.")]
    public Vector3? Rotation
    {
        get;
        init;
    }

    [Description("How large it is instead: metres for a box, times the size of the prefab for a prefab.")]
    public Vector3? Size
    {
        get;
        init;
    }

    [Description("What a box is made of instead.")]
    public string? Material
    {
        get;
        init;
    }

    [Description("A prefab that takes its place: \"nest\" is prefabs/nest.prefab.")]
    public string? Prefab
    {
        get;
        init;
    }

    [Description("Takes the pieces away with all that grows on them, such as the branches and leaves of a branch. false brings back those that were taken away and keeps their other changes.")]
    public bool? Removed
    {
        get;
        init;
    }
}

public sealed class ChangePiece(IPrefabs prefabs) : LevelOperation<ChangePieceRequest>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    public override string Name => "change_piece";

    public override string Description =>
        "Changes, replaces or removes pieces of a living object. The change stays when the object grows again. Each changed piece is an object in it from then on, " +
        "which can also be moved, turned and scaled like others. What grows on a piece goes along when it is moved, turned or removed. bring_back_piece takes it back.";

    protected override void Execute(ChangePieceRequest request, IEditContext context)
    {
        var document = context.Document;
        var thing = context.FindLiving(request.Object);
        if (document.Growths.Of(document.IdOf(thing)) is { Problem: null, Progress: < 1 })
        {
            prefabs.Update(document, Patience); // It may have been planted a moment ago, by the step before this one.
        }

        if (request.Pieces.Count == 0 || (request.Position != null && request.Pieces.Count > 1))
        {
            throw new LevelEditException("out_of_range", $"There are {request.Pieces.Count} pieces.", "Name at least one, and exactly one to give it a position.");
        }

        if (request.Size is { } wanted && (!LevelPrefabs.IsUsable(wanted) || Math.Min(wanted.X, Math.Min(wanted.Y, wanted.Z)) <= 0))
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"size is [{wanted.X}, {wanted.Y}, {wanted.Z}]."),
                FormattableString.Invariant($"Use {LevelPrefabs.SmallestFactor} to {LevelPrefabs.LargestFactor} for every axis."));
        }

        var path = request.Prefab == null ? null : LevelFiles.PrefabPathFor(request.Prefab);
        if (path != null)
        {
            prefabs.Require(document, path);
        }

        foreach (var name in request.Pieces.Distinct())
        {
            // Everything on it can be removed even when it is no piece itself. There is nothing else about it that could change.
            var isOnlyRemoved = request is { Removed: true, Position: null, Rotation: null, Size: null, Material: null, Prefab: null };
            var entity = context.ChangeOf(thing, name, isOnlyRemoved);
            var registry = document.Registry;
            registry.TryGet<ByHand>(entity, out var by);
            if (request.Removed is { } isRemoved)
            {
                context.Set(entity, by with { IsRemoved = isRemoved });
            }

            if (request.Position != null || request.Rotation != null)
            {
                var pose = document.PoseOf(entity);
                context.Place(entity, new Pose(request.Position is { } position ? context.Snap(position) : pose.Position,
                    request.Rotation is { } degrees ? Pose.RotationFromDegrees(degrees) : pose.Rotation));
            }

            if (request.Size == null && request.Material == null && path == null)
            {
                continue;
            }

            if (!document.Growths.TryGetPiece(entity, out _, out var piece))
            {
                throw new LevelEditException("lost_piece", $"\"{name}\" does not grow any more, so its form cannot be changed.", "Bring the setting back with which it grew, or use bring_back_piece to forget the change.");
            }

            var link = registry.TryGet<PrefabLink>(entity, out var own) ? own : piece.Prefab.Length > 0 ? new PrefabLink(piece.Prefab).WithFactor(piece.Size) : (PrefabLink?)null;
            if (path != null || (link != null && request.Size != null && request.Material == null))
            {
                context.Remove<SolidShape>(entity);
                context.Remove<PieceMaterial>(entity);
                context.Set(entity, new PrefabLink(path ?? link!.Value.Path).WithFactor(request.Size ?? (path == null ? link!.Value.Factor : Vector3.One)));
                continue;
            }

            if (link != null)
            {
                throw new LevelEditException("not_a_solid", $"\"{name}\" is a copy of \"{link.Value.Path}\", so its material is a matter of that prefab.");
            }

            var material = request.Material ?? (registry.TryGet<PieceMaterial>(entity, out var other) ? other.Material : piece.Material);
            if (request.Size is { } size)
            {
                context.Remove<PieceMaterial>(entity);
                context.Set(entity, new SolidShape(Growth.BoxOf(piece with { Size = size, Material = material })));
            }
            else if (document.TryGetSolid(entity, out var solid))
            {
                context.Set(entity, new SolidShape(solid.WithFaces(face => face with { Material = material })));
            }
            else
            {
                context.Set(entity, new PieceMaterial(material));
            }
        }
    }
}

/// <summary>Takes back what was changed by hand.</summary>
public sealed record BringBackPieceRequest
{
    [Description("Name or id of the living object.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Names of its pieces, for example [\"branch 3/branch 1\"]. All changed ones when left out.")]
    public IReadOnlyList<string> Pieces
    {
        get;
        init;
    } = [];
}

public sealed class BringBackPiece : LevelOperation<BringBackPieceRequest>
{
    public override string Name => "bring_back_piece";

    public override string Description =>
        "Lets pieces of a living object grow as the script says again: removed ones come back, changed ones are like before. Also forgets changes to pieces that do not grow any more.";

    protected override void Execute(BringBackPieceRequest request, IEditContext context)
    {
        var document = context.Document;
        var thing = context.FindLiving(request.Object);
        var id = document.IdOf(thing);
        var changed = document.MembersOf(thing).Where(document.Registry.Has<ByHand>).ToList();
        var missing = request.Pieces.Where(name => document.Growths.ChangeOf(id, new PieceName(name)) == null).ToList();
        if (missing.Count > 0 || changed.Count == 0)
        {
            var names = changed.Select(entity => document.Registry.TryGet<ByHand>(entity, out var by) ? $"\"{by.Piece.Path}\"" : "").Take(10);
            throw new LevelEditException("unknown_piece", missing.Count > 0 ? $"\"{missing[0]}\" of {document.NameOf(thing)} was not changed by hand." : $"Nothing of {document.NameOf(thing)} was changed by hand.",
                changed.Count == 0 ? null : $"These were: {string.Join(", ", names)}.");
        }

        // By name and not by object, because two people can have changed the same piece.
        var forgotten = changed.Where(entity => request.Pieces.Count == 0 || (document.Registry.TryGet<ByHand>(entity, out var by) && request.Pieces.Contains(by.Piece.Path))).ToHashSet();
        foreach (var entity in forgotten)
        {
            context.BringBack(entity, forgotten);
        }
    }
}
