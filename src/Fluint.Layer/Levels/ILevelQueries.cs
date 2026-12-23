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
    ///     hit is what a person would see. An object is listed once per face that is hit.
    /// </summary>
    IReadOnlyList<LevelRayHit> Raycast(LevelDocument document, Vector3 origin, Vector3 direction,
        float maxDistance = float.PositiveInfinity);

    /// <summary>The solids and entities in a box, oldest first.</summary>
    /// <param name="document">The level.</param>
    /// <param name="box">In world space.</param>
    /// <param name="whole">True: only what is completely inside. False: also what reaches in.</param>
    IReadOnlyList<Entity> InBox(LevelDocument document, LevelBounds box, bool whole = false);

    /// <summary>How two solids lie relative to each other: apart, touching or overlapping, and by how much.</summary>
    /// <exception cref="LevelEditException">One of them is not a solid.</exception>
    SolidRelationInfo Compare(LevelDocument document, Entity first, Entity second);
}

/// <summary>A place where a ray meets a face.</summary>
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
