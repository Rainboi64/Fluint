//
// PlaceCopy.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Puts a prefab into the level.</summary>
public sealed record PlaceCopyRequest
{
    [Description("The prefab: \"door\" is prefabs/door.prefab. A path with a folder also works.")]
    public required string Prefab
    {
        get;
        init;
    }

    [Description("Where the origin of the prefab goes, in metres. For one made with make_prefab that is the middle of its underside.")]
    public required Vector3 Position
    {
        get;
        init;
    }

    [Description("Degrees about the X, Y and Z axis. [0, 90, 0] turns it a quarter counter-clockwise, seen from above.")]
    public Vector3 Rotation
    {
        get;
        init;
    }

    [Description("How many times as large as the prefab, along its own axes. A negative number mirrors. [1, 1, 1] when left out.")]
    public Vector3? Size
    {
        get;
        init;
    }

    [Description("The copy's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Name or id of the group to put it in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class PlaceCopy(IPrefabs prefabs) : LevelOperation<PlaceCopyRequest>
{
    public override string Name => "place_copy";

    public override string Description =>
        "Places a copy of a prefab. It stays linked: when the prefab changes, so does every copy. Move, turn, scale, duplicate and name it like any object.";

    protected override void Execute(PlaceCopyRequest request, IEditContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Prefab))
        {
            throw new LevelEditException("unknown_prefab", "The name of the prefab is empty.");
        }

        var path = LevelFiles.PrefabPathFor(request.Prefab);
        prefabs.Require(context.Document, path);
        var factor = request.Size ?? Vector3.One;
        if (!LevelPrefabs.IsUsable(factor))
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"size is [{factor.X}, {factor.Y}, {factor.Z}]."),
                FormattableString.Invariant($"Use {LevelPrefabs.SmallestFactor} to {LevelPrefabs.LargestFactor} for every axis; negative numbers mirror."));
        }

        var entity = context.Create(request.Name, LevelFiles.PrefabNameOf(path));
        context.Set(entity, new Pose(context.Snap(request.Position), Pose.RotationFromDegrees(request.Rotation)));
        context.Set(entity, new PrefabLink(path).WithFactor(factor));
        if (context.Document.ContentOf(entity)?.Source is { } source && source.IsLoose())
        {
            context.Set(entity, new Loose());
        }

        context.PutInGroup(entity, request.Group);
    }
}
