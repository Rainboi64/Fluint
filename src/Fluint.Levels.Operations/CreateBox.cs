//
// CreateBox.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>A block with six faces.</summary>
public sealed record CreateBoxRequest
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

public sealed class CreateBox : LevelOperation<CreateBoxRequest>
{
    public override string Name => "create_box";

    public override string Description =>
        "Creates a rectangular block, such as a wall, floor or crate, that fills the box between two corners.";

    protected override void Execute(CreateBoxRequest request, IEditContext context)
    {
        var shape = SolidShapes.Box(context.SnapBox(request.Min, request.Max), request.Material);
        context.PutInGroup(context.CreateSolid(request.Name, "box", shape), request.Group);
    }
}
