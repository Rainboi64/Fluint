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

    [Description("How much larger the image is than its material says, [across, up]: 2 is twice as wide or high, a negative number mirrors it. For a material that gives no size these are the metres of one repeat. Not zero.")]
    public Vector2? Scale
    {
        get;
        init;
    }

    [Description("Shift, [across, up], in metres of the image in its own size: for one that is a metre wide 0.5 is half a repeat. move_image is easier.")]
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
        "Sets how images lie on faces: size, shift, rotation, and whether they are fixed to the world or to the object. " +
        "When only space changes, the image stays where it is. To change what is there, move_image, turn_image, scale_image and fit_image are easier.";

    protected override void Execute(SetUvRequest request, IEditContext context)
    {
        if (request.Scale is { } scale && (Math.Abs(scale.X) < 1e-4f || Math.Abs(scale.Y) < 1e-4f))
        {
            throw new LevelEditException("out_of_range", "scale is 0.", "1 is the size that the material gives the image, for example [2, 2] is twice that.");
        }

        foreach (var entity in context.FindSolids(request.Objects))
        {
            var faces = context.FindFaces(entity, request.Faces);
            var (solid, pose) = (context.SolidOf(entity), context.Document.PoseOf(entity));
            context.Set(entity, new SolidShape(solid.WithFaces(face =>
                faces.Contains(face.Id) ? face with { Mapping = Change(Kept(solid, face, pose, request), request) } : face)));
        }
    }

    private static TextureMapping Kept(Solid solid, SolidFace face, Pose pose, SetUvRequest request)
    {
        var mapping = face.Mapping with { Space = request.Space ?? face.Mapping.Space };
        var normal = solid.Normal(face);
        return mapping == face.Mapping || normal == Double3.Zero || request is not { Align: null, Scale: null, Offset: null, Rotation: null } ? mapping
            : mapping.LyingAs(face.Mapping, solid.Position(face.Vertices[0]), normal, pose, point => point, normal, pose);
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
