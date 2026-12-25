//
// SoftEdge.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>An edge that is only there because something round is made of flat faces, see <see cref="SolidShading" />. It is seen when it is the outline.</summary>
/// <param name="Left">Where the face on one side looks.</param>
/// <param name="Right">Where the one on the other side looks.</param>
/// <param name="Room">Above 0 at a seam, see <see cref="SoftSolidEdge.Room" />. Drawings show those with a thin line.</param>
internal readonly record struct SoftEdge(Vector3 Left, Vector3 Right, float Room)
{
    /// <summary>One for each edge of the solid, null for those that everybody sees. Null altogether when nothing is round.</summary>
    public static SoftEdge?[]? Of(Solid solid, Pose pose)
    {
        if (SolidShading.Of(solid) is not { } shading)
        {
            return null;
        }

        var result = new SoftEdge?[solid.Topology.Edges.Length];
        foreach (var edge in shading.Edges)
        {
            result[edge.Number] = new SoftEdge(edge.Left.ToVector3(), edge.Right.ToVector3(), (float)edge.Room).TurnedBy(pose);
        }

        return result;
    }

    /// <summary>The same edge of something that is turned.</summary>
    public SoftEdge TurnedBy(Pose pose)
    {
        return this with { Left = pose.DirectionToWorld(Left).ToVector3(), Right = pose.DirectionToWorld(Right).ToVector3() };
    }
}
