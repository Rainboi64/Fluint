//
// SetUv.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Changes how textures lie on faces. Only what is given changes.</summary>
public sealed record SetUvRequest
{
    [Description("Names or ids of objects. A group stands for everything in it; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("Face ids, directions (\"up\", \"north\" ...) or \"all\".")]
    public FaceSelector Faces
    {
        get;
        init;
    } = FaceSelector.All;

    [Description("\"world\": the pattern stays put when the block moves. \"object\": it moves along (texture lock).")]
    public TextureSpace? Space
    {
        get;
        init;
    }

    [Description("\"axis\": along the nearest world axes. \"face\": along the face, without stretching on slopes.")]
    public TextureAlign? Align
    {
        get;
        init;
    }

    [Description("Metres covered by one repeat of the texture, [across, up]. Not zero.")]
    public Vector2? Scale
    {
        get;
        init;
    }

    [Description("Shift in repeats, [across, up].")]
    public Vector2? Offset
    {
        get;
        init;
    }

    [Description("Counter-clockwise, in degrees.")]
    public float? Rotation
    {
        get;
        init;
    }
}

public sealed class SetUv : LevelOperation<SetUvRequest>
{
    public override string Name => "set_uv";

    public override string Description =>
        "Changes how textures lie on faces: size, shift, rotation, and whether they are fixed to the world or to the object.";

    protected override void Execute(SetUvRequest request, IEditContext context)
    {
        if (request.Scale is { } scale && (Math.Abs(scale.X) < 1e-4f || Math.Abs(scale.Y) < 1e-4f))
        {
            throw new LevelEditException("out_of_range", "scale is 0.", "It is the size of one repeat in metres, for example [2, 2].");
        }

        foreach (var entity in context.FindSolids(request.Objects))
        {
            var faces = context.FindFaces(entity, request.Faces);
            context.Set(entity, new SolidShape(context.SolidOf(entity).WithFaces(face =>
                faces.Contains(face.Id) ? face with { Mapping = Change(face.Mapping, request) } : face)));
        }
    }

    private static TextureMapping Change(TextureMapping mapping, SetUvRequest request)
    {
        return mapping with
        {
            Space = request.Space ?? mapping.Space,
            Align = request.Align ?? mapping.Align,
            Scale = request.Scale ?? mapping.Scale,
            Offset = request.Offset ?? mapping.Offset,
            Rotation = request.Rotation ?? mapping.Rotation
        };
    }
}
