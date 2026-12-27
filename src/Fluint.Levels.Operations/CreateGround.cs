//
// CreateGround.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Flat ground that can be sculpted.</summary>
public sealed record CreateGroundRequest
{
    [Description("Its middle, in metres.")]
    public Vector3 Position
    {
        get;
        init;
    }

    [Description("How long it is from west to east and from north to south, in metres.")]
    public Vector2 Size
    {
        get;
        init;
    } = new(64, 64);

    [Description("The side of the squares it is made of, in metres. Smaller ones show finer shapes and take more room.")]
    public float Cell
    {
        get;
        init;
    } = 1;

    [Description("The new object's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Material name, for example \"grass\".")]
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

public sealed class CreateGround : LevelOperation<CreateGroundRequest>
{
    public override string Name => "create_ground";

    public override string Description =>
        "Creates flat ground, such as land or snow, that shape_ground raises and lowers. It has only an upper side. For a floor with edges use create_box.";

    protected override void Execute(CreateGroundRequest request, IEditContext context)
    {
        var (east, south) = (request.Size.X / request.Cell, request.Size.Y / request.Cell);
        if (!(east <= GroundHeights.MostSide) || !(south <= GroundHeights.MostSide) || !GroundHeights.IsUsable((int)MathF.Round(east), (int)MathF.Round(south), request.Cell))
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"Ground cannot be {request.Size.X} x {request.Size.Y} m in squares of {request.Cell} m."),
                $"It has 1 to {GroundHeights.MostSide} squares along each side.");
        }

        var entity = context.Create(request.Name, "ground");
        context.Set(entity, Pose.At(context.Snap(request.Position)));
        context.Set(entity, new Ground(request.Material, GroundHeights.Flat((int)MathF.Round(east), (int)MathF.Round(south), request.Cell)));
        context.PutInGroup(entity, request.Group);
    }
}
