//
// CreateCylinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>An upright or lying prism with many sides.</summary>
public sealed record CreateCylinderRequest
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

    [Count(3, 128)]
    [Description("Number of sides, 3 to 128.")]
    public int Sides
    {
        get;
        init;
    } = 16;

    [Description("The axis it is round about: \"y\" stands upright, \"x\" and \"z\" lie down.")]
    public LevelAxis Axis
    {
        get;
        init;
    } = LevelAxis.Y;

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

public sealed class CreateCylinder : LevelOperation<CreateCylinderRequest>
{
    public override string Name => "create_cylinder";

    public override string Description =>
        "Creates a cylinder with flat sides, such as a pillar or pipe, that fills the box between two corners.";

    protected override void Execute(CreateCylinderRequest request, IEditContext context)
    {
        OperationHelpers.CheckRange("sides", request.Sides, 3, 128);
        var box = context.SnapBox(request.Min, request.Max);
        var shape = SolidShapes.Cylinder(box, request.Axis, request.Sides, request.Material);
        context.PutInGroup(context.CreateSolid(request.Name, "cylinder", shape), request.Group);
    }
}
