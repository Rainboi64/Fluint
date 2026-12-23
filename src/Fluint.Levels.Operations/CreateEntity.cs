//
// CreateEntity.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>A point that means something to the game.</summary>
public sealed record CreateEntityRequest
{
    [Description("What it is, for example \"light\" or \"player_start\".")]
    public required string Class
    {
        get;
        init;
    }

    [Description("Where it is, in metres.")]
    public required Vector3 Position
    {
        get;
        init;
    }

    [Description("Degrees about the X, Y and Z axis. At [0, 0, 0] it looks north (-Z); [0, 90, 0] looks west.")]
    public Vector3 Rotation
    {
        get;
        init;
    }

    [Description("Settings, for example {\"intensity\": 5, \"color\": [1, 0.9, 0.8]}.")]
    public PropertyMap Properties
    {
        get;
        init;
    } = PropertyMap.Empty;

    [Description("The new object's name, unique in the level. Chosen automatically when left out.")]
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

public sealed class CreateEntity : LevelOperation<CreateEntityRequest>
{
    public override string Name => "create_entity";

    public override string Description =>
        "Creates a point with a class and properties, such as a light or a spawn point. It is exported as a named node that carries the properties.";

    protected override void Execute(CreateEntityRequest request, IEditContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Class))
        {
            throw new LevelEditException("invalid_class", "The class is empty.", "For example \"light\" or \"player_start\".");
        }

        var entity = context.Create(request.Name, request.Class);
        context.Set(entity, new Pose(context.Snap(request.Position), Pose.RotationFromDegrees(request.Rotation)));
        context.Set(entity, new EntityClass(request.Class, request.Properties));
        context.PutInGroup(entity, request.Group);
    }
}
