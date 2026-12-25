//
// OutlineOperation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Makes a new block by moving an outline, or a face of a block, through space.</summary>
public abstract record OutlineRequest
{
    [Description("The corners of the outline in order, in metres as [x, y, z]. At least three, all in one plane, which may lean. It may go in and out, but not cross itself. Taken as they are, without the grid.")]
    public IReadOnlyList<Vector3>? Points
    {
        get;
        init;
    }

    [Description("Instead of points: the name or id of a block. One of its faces is the outline, with its holes. The block stays as it is.")]
    public string? Object
    {
        get;
        init;
    }

    [Description("With object: which face, as an id or a direction such as \"up\". It has to be one flat face.")]
    public FaceSelector? Face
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

    [Description("Material name for all faces, for example \"brick\". That of the face when left out.")]
    public string? Material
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

/// <summary>What those operations share: where the outline comes from, and that only a sound solid gets into the level.</summary>
public abstract class OutlineOperation<TRequest>(ILevelQueries queries) : LevelOperation<TRequest> where TRequest : OutlineRequest
{
    // More than this is no block to work with, and would make everybody wait.
    private const int MostFaces = 20000;

    private protected static void CheckFaces(int faces)
    {
        if (faces > MostFaces)
        {
            throw new LevelEditException("too_many", $"This would have {faces} faces.", $"Use fewer steps, sides or points: at most {MostFaces} faces.");
        }
    }

    /// <summary>The outline that is meant, or null when the request has none.</summary>
    private protected static Profile? ProfileOf(OutlineRequest request, IEditContext context)
    {
        switch (request)
        {
            case { Points: { } points, Object: null, Face: null }:
                return Profile.Of(points);
            case { Points: null, Object: { } name, Face: { } face }:
                var entity = context.Find(name);
                var solid = context.SolidOf(entity);
                return context.FindFaces(entity, face) is [var only] ? Profile.Of(solid, solid.Face(only), context.Document.PoseOf(entity))
                    : throw new LevelEditException("one_face", "Several faces are meant, and only one can be the outline.", "Give the id of one face.");
            case { Points: null, Object: null, Face: null }:
                return null;
            default:
                throw new LevelEditException("missing_parameter", "It is not clear what the outline is.", "Give either points, or object and face.");
        }
    }

    private protected void Create(OutlineRequest request, IEditContext context, string kind, Solid solid)
    {
        var report = queries.Validate(solid);
        if (!report.IsClosed || !report.Problems.IsEmpty)
        {
            throw new LevelEditException("not_sound", $"No sound block comes out of this. {(report.Problems.IsEmpty ? "" : report.Problems[0].Message)}".TrimEnd(),
                "Use fewer or larger details in the outline, or put the axis or the line somewhere else.");
        }

        context.PutInGroup(context.CreateSolid(request.Name, kind, solid), request.Group);
    }
}
