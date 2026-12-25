//
// CreateStairs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>A flight of stairs in one solid piece.</summary>
public sealed record CreateStairsRequest
{
    [Description("One corner of the box to fill, in metres as [x, y, z]. X is east, Y up, Z south.")]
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

    [Count(1, 256)]
    [Description("Number of steps, 1 to 256. Each is (height / steps) high; about 0.18 m is comfortable.")]
    public required int Steps
    {
        get;
        init;
    }

    [Description("The direction you walk to go up: north, south, east or west.")]
    public HorizontalDirection Rises
    {
        get;
        init;
    } = HorizontalDirection.North;

    [Description("The new object's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Material name for all faces, for example \"brick\".")]
    public string Material
    {
        get;
        init;
    } = "";

    [Description("Name or id of the group to put it in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class CreateStairs : LevelOperation<CreateStairsRequest>
{
    public override string Name => "create_stairs";

    public override string Description =>
        "Creates a flight of stairs that fills the box between two corners. The top step is level with the top of the box.";

    protected override void Execute(CreateStairsRequest request, IEditContext context)
    {
        OperationHelpers.CheckRange("steps", request.Steps, 1, 256);
        var box = context.SnapBox(request.Min, request.Max);
        var shape = SolidShapes.Stairs(box, request.Rises.ToDirection(), request.Steps, request.Material);
        context.PutInGroup(context.CreateSolid(request.Name, "stairs", shape), request.Group);
    }
}
