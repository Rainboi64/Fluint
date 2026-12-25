//
// OutlineSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>A flat area that something is made of: one that was drawn, or a face of a block.</summary>
/// <param name="Loops">Its corners in the world. The first loop goes around it, the others around its holes.</param>
/// <param name="Plane">What it lies in.</param>
internal sealed record OutlineSource(IReadOnlyList<IReadOnlyList<Vector3>> Loops, SketchPlane Plane)
{
    /// <summary>The block that it is a face of, and which. Null when it was drawn.</summary>
    public (StableId Block, int Id)? Face
    {
        get;
        init;
    }

    public Vector3 Middle
    {
        get
        {
            var corners = Loops[0].Select(Plane.ToPlane).ToList();
            return Plane.ToWorld((corners.Aggregate(Vector2.Min) + corners.Aggregate(Vector2.Max)) / 2);
        }
    }

    public static OutlineSource? OfFace(IMapContext context, StableId block, int face)
    {
        var document = context.Document;
        if (!document.Registry.TryGetEntity(block, out var entity) || !document.TryGetSolid(entity, out var solid) || !solid.TryGetFace(face, out var side))
        {
            return null;
        }

        var pose = document.PoseOf(entity);
        List<IReadOnlyList<Vector3>> loops = [.. solid.Loops(side).Select(IReadOnlyList<Vector3> (loop) => [.. loop.Select(id => pose.ToWorld(solid.Position(id)).ToVector3())])];
        var plane = SketchPlane.Through(loops[0][0], pose.DirectionToWorld(solid.Normal(side)).ToVector3());
        return new OutlineSource(loops, plane with { Block = block, Thing = block, Face = face, Corners = [.. loops.SelectMany(loop => loop).Select(plane.ToPlane)] }) { Face = (block, face) };
    }

    /// <summary>Says in a request what the outline is.</summary>
    /// <param name="request">The parameters of the operation.</param>
    /// <param name="isPreview">It is only tried out where the block does not exist. Holes are left out then.</param>
    public void AddTo(IDictionary<string, object> request, bool isPreview)
    {
        if (Face is var (block, id) && !isPreview)
        {
            (request["object"], request["face"]) = (block.ToString(), id);
        }
        else
        {
            request["points"] = Loops[0];
        }
    }

    public IEnumerable<(Vector3 From, Vector3 To)> Lines()
    {
        return Loops.SelectMany(loop => loop.Select((point, i) => (point, loop[(i + 1) % loop.Count])));
    }
}
