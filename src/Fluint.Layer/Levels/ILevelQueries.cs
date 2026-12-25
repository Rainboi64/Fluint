//
// ILevelQueries.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>Answers questions about a document without changing it. Stateless.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelQueries : IModule
{
    /// <summary>The whole level as data.</summary>
    LevelDescription Describe(LevelDocument document, bool withGeometry = false);

    /// <summary>One object as data.</summary>
    LevelObjectInfo Describe(LevelDocument document, Entity entity, bool withGeometry = false);

    /// <summary>Checks a solid. See <see cref="SolidProblemKind" /> for what it looks for.</summary>
    SolidReport Validate(Solid solid);

    /// <summary>
    ///     Everything a ray hits, nearest first. Hidden objects and the backs of faces do not count, so the first
    ///     hit is what a person would see. An object is listed once per face that is hit. What is hit in a copy of a
    ///     prefab has the id of the copy and a name such as <c>door-1/leaf</c>.
    /// </summary>
    IReadOnlyList<LevelRayHit> Raycast(LevelDocument document, Vector3 origin, Vector3 direction,
        float maxDistance = float.PositiveInfinity);

    /// <summary>The solids, entities and copies of prefabs in a box, oldest first.</summary>
    /// <param name="document">The level.</param>
    /// <param name="box">In world space.</param>
    /// <param name="whole">True: only what is completely inside. False: also what reaches in.</param>
    IReadOnlyList<Entity> InBox(LevelDocument document, LevelBounds box, bool whole = false);

    /// <summary>How two solids lie relative to each other: apart, touching or overlapping, and by how much.</summary>
    /// <exception cref="LevelEditException">One of them is not a solid.</exception>
    /// <remarks>A copy of a prefab counts as one solid with several parts.</remarks>
    SolidRelationInfo Compare(LevelDocument document, Entity first, Entity second);

    /// <summary>The same for two shapes, such as parts of copies, that are not objects of their own.</summary>
    SolidRelationInfo Compare(Solid first, Pose firstPose, Solid second, Pose secondPose);

    /// <summary>
    ///     Only <see cref="SolidRelationInfo.OverlapVolume" />, and 0 when they touch, are apart or are open. Much quicker for shapes with many faces, because
    ///     nobody has to find out how far apart they are. May be called on several threads.
    /// </summary>
    double SharedVolume(Solid first, Pose firstPose, Solid second, Pose secondPose);

    /// <summary>The surface of a solid, cut into triangles. For whoever compares the same solids again and again in other places, and keeps this meanwhile.</summary>
    SolidSurface SurfaceOf(Solid solid);

    /// <summary>As for two solids, and quicker, because nothing has to be cut into triangles.</summary>
    double SharedVolume(SolidSurface first, Pose firstPose, SolidSurface second, Pose secondPose);
}

/// <summary>A solid as triangles, relative to its own origin.</summary>
/// <param name="Triangles">Counter-clockwise as seen from outside, each with the id of its face.</param>
/// <param name="IsClosed">Without holes, so that it has an inside.</param>
public sealed record SolidSurface(IReadOnlyList<SurfaceTriangle> Triangles, bool IsClosed);

/// <summary>One triangle of a <see cref="SolidSurface" />.</summary>
public readonly record struct SurfaceTriangle(Double3 A, Double3 B, Double3 C, int Face);

/// <summary>A place where a ray meets a face. The face of a surface is 0.</summary>
public sealed record LevelRayHit(StableId Id, string Name, int Face, LevelDirection Side, Vector3 Point,
    Vector3 Normal, double Distance);

public enum SolidRelation
{
    /// <summary>There is space between them.</summary>
    Apart,

    /// <summary>Their surfaces meet but neither is inside the other.</summary>
    Touching,

    /// <summary>They share a volume.</summary>
    Overlapping
}

/// <summary>The result of comparing two solids.</summary>
/// <param name="Relation">Which of the three cases it is.</param>
/// <param name="Gap">The shortest distance between them in metres; 0 unless they are apart.</param>
/// <param name="From">The point of the first solid that is closest to the second. Null when they overlap.</param>
/// <param name="To">The point of the second solid that is closest to the first. Null when they overlap.</param>
/// <param name="OverlapVolume">
///     What they share, in cubic metres. Null when one of them is not closed, because then it has no inside.
/// </param>
/// <param name="OverlapBounds">Where their bounding boxes overlap; the shared volume lies in it.</param>
public sealed record SolidRelationInfo(SolidRelation Relation, double Gap, Vector3? From, Vector3? To,
    double? OverlapVolume, LevelBounds? OverlapBounds);
