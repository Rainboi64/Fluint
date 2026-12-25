//
// IDimensions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Measuring;

/// <summary>One end of a dimension as somebody asks for it. Everything is in the world.</summary>
public sealed record MeasuredPlace
{
    [Description("Name or id of what the end holds on to: a block, a copy or a point, no group. Left out, it is only a place in the level.")]
    public string? Object
    {
        get;
        init;
    }

    [Description("A point in the world. When a corner, the middle of an edge or a centre of the object is exactly there, the end holds on to that. With edge, face or along: which place on it is meant, which decides the side of an angle.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("The id of a corner of the block. level-describe with geometry lists them.")]
    public int? Corner
    {
        get;
        init;
    }

    [Description("An edge of the block, for example [0, 1]. One of something round means the whole circle.")]
    public SolidEdge? Edge
    {
        get;
        init;
    }

    [Description("The id of a face of the block.")]
    public int? Face
    {
        get;
        init;
    }

    [Description("The middle of the edge or the face, or the centre of the circle, instead of all of it.")]
    public bool Middle
    {
        get;
        init;
    }

    [Description("For things without ids, such as copies: a line through at in this direction.")]
    public Vector3? Along
    {
        get;
        init;
    }

    [Description("For things without ids, such as copies: a plane through at that looks this way.")]
    public Vector3? Facing
    {
        get;
        init;
    }
}

/// <summary>What a dimension shows, where things are now. Everything is in the world.</summary>
public sealed record DimensionReading
{
    public required DimensionKind Kind
    {
        get;
        init;
    }

    /// <summary>In metres or degrees. Null when what it held on to is gone.</summary>
    public required double? Value
    {
        get;
        init;
    }

    /// <summary>For something round: only a part of a circle is there, and the value is its radius.</summary>
    public bool IsRadius
    {
        get;
        init;
    }

    /// <summary>Whether what was at the beginning is gone.</summary>
    public bool IsFromLost
    {
        get;
        init;
    }

    /// <summary>Whether what was at the end is gone.</summary>
    public bool IsToLost
    {
        get;
        init;
    }

    public bool IsLost => IsFromLost || IsToLost;

    /// <summary>Where it begins at the thing.</summary>
    public Double3 From
    {
        get;
        init;
    }

    /// <summary>Where it ends at the thing.</summary>
    public Double3 To
    {
        get;
        init;
    }

    /// <summary>The ends of its own line: of the straight line, of the arc, or of the pointer to the circle.</summary>
    public Double3 LineFrom
    {
        get;
        init;
    }

    public Double3 LineTo
    {
        get;
        init;
    }

    /// <summary>The tip of an angle, or the centre of a circle.</summary>
    public Double3 Center
    {
        get;
        init;
    }

    /// <summary>At right angles to a circle.</summary>
    public Double3 Axis
    {
        get;
        init;
    }

    /// <summary>Of the arc of an angle, or of the circle that is measured.</summary>
    public double Radius
    {
        get;
        init;
    }

    /// <summary>The point that <see cref="Dimension.Aside" /> begins at.</summary>
    public Double3 Middle
    {
        get;
        init;
    }
}

/// <summary>Knows what dimensions measure. It keeps nothing and never changes a level.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IDimensions : IModule
{
    /// <summary>What a dimension shows, also while things move because the level runs.</summary>
    DimensionReading Read(LevelDocument document, in Dimension dimension);

    /// <summary>The dimension that somebody means who names one or two places.</summary>
    /// <param name="document">The level.</param>
    /// <param name="find">Finds the object that a <see cref="MeasuredPlace.Object" /> names.</param>
    /// <param name="from">Where it begins. An edge or something round needs no other end.</param>
    /// <param name="to">Where it ends, or null.</param>
    /// <param name="way">Which part of it counts.</param>
    /// <param name="aside">Where its line is, in the world, see <see cref="Dimension.Aside" />. A good place when null.</param>
    /// <exception cref="LevelEditException">There is nothing to measure. Says why.</exception>
    Dimension Make(LevelDocument document, Func<string, Entity> find, MeasuredPlace from, MeasuredPlace? to, DimensionWay way, Vector3? aside);

    /// <summary>The same dimension with something changed. What is null stays as it is.</summary>
    /// <param name="document">The level.</param>
    /// <param name="find">Finds the object that a <see cref="MeasuredPlace.Object" /> names.</param>
    /// <param name="dimension">As it is.</param>
    /// <param name="from">Another place to begin at.</param>
    /// <param name="to">Another place to end at.</param>
    /// <param name="way">Which part of it counts.</param>
    /// <param name="aside">Where its line is, in the world, from <see cref="DimensionReading.Middle" />.</param>
    /// <exception cref="LevelEditException">There would be nothing to measure. Says why.</exception>
    Dimension Change(LevelDocument document, Func<string, Entity> find, in Dimension dimension, MeasuredPlace? from, MeasuredPlace? to, DimensionWay? way, Vector3? aside);

    /// <summary>The line or plane that a place is on: that of an edge, of a face or of a guide. For something round it is the axis.</summary>
    /// <returns>A point on it, and its direction with length 1, which for a plane looks away from it.</returns>
    /// <exception cref="LevelEditException">It is a point.</exception>
    (Double3 At, Double3 Direction, bool IsPlane) LineOf(LevelDocument document, Func<string, Entity> find, MeasuredPlace place);

    /// <summary>
    ///     What becomes of the dimensions that hold on to things which are about to be deleted: they stay where they are and know that something is
    ///     gone. Asked while the things are still there.
    /// </summary>
    IReadOnlyList<(Entity Entity, Dimension Dimension)> LeaveBehind(LevelDocument document, IReadOnlyCollection<Entity> gone);
}
