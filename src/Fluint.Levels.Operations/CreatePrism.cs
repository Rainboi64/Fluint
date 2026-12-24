//
// CreatePrism.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>A block with any outline.</summary>
public sealed record CreatePrismRequest
{
    [Description("The corners of the outline in order, in metres as [x, y, z]. At least three, all in one plane, which may lean. It may go in and out, but not cross itself. Taken as they are, without the grid.")]
    public required IReadOnlyList<Vector3> Points
    {
        get;
        init;
    }

    [Description("How far and where to the outline is pulled, in metres. [0, 3, 0] makes an outline on the ground 3 m high.")]
    public required Vector3 By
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

public sealed class CreatePrism : LevelOperation<CreatePrismRequest>
{
    public override string Name => "create_prism";

    public override string Description =>
        "Creates one block from an outline of any shape, such as the floor plan of a house, a star or something with curves, by pulling it out of its plane. "
        + "\"subtract\" takes the same outline to cut a hole of that shape.";

    protected override void Execute(CreatePrismRequest request, IEditContext context)
    {
        var shape = PulledOutline.Of(request.Points, request.By).ToSolid(request.Material);
        context.PutInGroup(context.CreateSolid(request.Name, "block", shape), request.Group);
    }
}
