//
// ImageOperation.cs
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

/// <summary>Which faces an operation on images is about.</summary>
public abstract record ImageRequest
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
}

/// <summary>What the operations share that move the images on faces. <c>set_uv</c> sets the same values directly.</summary>
public abstract class ImageOperation<TRequest> : LevelOperation<TRequest> where TRequest : ImageRequest
{
    protected static void Change(TRequest request, IEditContext context, Func<ImageFace, TextureMapping> change)
    {
        foreach (var entity in context.FindSolids(request.Objects))
        {
            var faces = context.FindFaces(entity, request.Faces);
            var (solid, pose) = (context.SolidOf(entity), context.Document.PoseOf(entity));
            context.Set(entity, new SolidShape(solid.WithFaces(face => faces.Contains(face.Id) && solid.Normal(face) != Double3.Zero
                ? face with { Mapping = change(new ImageFace(solid, face, pose)) }
                : face)));
        }
    }

    /// <summary>The middle of all faces meant, in the world. Turned around one point, walls side by side still fit together.</summary>
    protected static Double3 MiddleOf(TRequest request, IEditContext context)
    {
        LevelBounds? all = null;
        foreach (var entity in context.FindSolids(request.Objects))
        {
            var faces = context.FindFaces(entity, request.Faces);
            var (solid, pose) = (context.SolidOf(entity), context.Document.PoseOf(entity));
            all = LevelBounds.Union(all, LevelBounds.Around(solid.Faces.Where(face => faces.Contains(face.Id)).SelectMany(solid.Corners).Select(corner => pose.ToWorld(corner).ToVector3())));
        }

        return all?.Center ?? Vector3.Zero;
    }

    /// <summary>One face, and where it is.</summary>
    protected readonly record struct ImageFace(Solid Solid, SolidFace Face, Pose Pose)
    {
        public TextureMapping Mapping => Face.Mapping;

        /// <summary>Another mapping, moved so that the image is where it was at one point of the world.</summary>
        public TextureMapping Around(Double3 pivot, TextureMapping mapping)
        {
            var (point, normal) = (Pose.ToLocal(pivot), Solid.Normal(Face));
            var (u, v) = Mapping.Project(point, normal, Pose);
            var (newU, newV) = mapping.Project(point, normal, Pose);
            return mapping with { Offset = new Vector2((float)(mapping.Offset.X + u - newU), (float)(mapping.Offset.Y + v - newV)) };
        }
    }
}
