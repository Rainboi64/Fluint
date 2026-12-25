//
// FlowThings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>What travels over a wire. All things on one wire are of one kind.</summary>
public enum FlowKind
{
    /// <summary>Only for ports: takes every kind, and what comes out is of the kind that went in.</summary>
    Any,

    /// <summary>Only a number, or a signal that something happened.</summary>
    Number,

    /// <summary>A place in the level with a direction. It is nothing yet; <c>place</c> makes a block there.</summary>
    Place,

    /// <summary>An object of the level: a solid or an entity.</summary>
    Block,

    /// <summary>A cell of the grid.</summary>
    Cell,

    /// <summary>A room that something can grow in: a place with a tilt, a size and a name.</summary>
    Space
}

/// <summary>Which kinds go together.</summary>
public static class FlowKinds
{
    /// <summary>Whether a wire can bring things of this kind to a port that wants that one.</summary>
    public static bool Fits(FlowKind kind, FlowKind wanted)
    {
        return kind == wanted || wanted is FlowKind.Any or FlowKind.Number || (wanted == FlowKind.Place && kind is FlowKind.Block or FlowKind.Cell);
    }

    /// <summary>What to do when they do not, or null.</summary>
    public static string? HintFor(FlowKind kind, FlowKind wanted)
    {
        return kind == FlowKind.Cell && wanted == FlowKind.Block ? "\"cells-to-blocks\" makes blocks of cells."
            : kind == FlowKind.Space ? "A space is a part of a living object and not a place in a level." : null;
    }
}

/// <summary>Where a thing is and where it looks.</summary>
/// <param name="Position">In metres.</param>
/// <param name="Direction">In degrees about the vertical axis: 0 is north, 90 west, as for every rotation in a level.</param>
public readonly record struct UprightPose(Vector3 Position, float Direction)
{
    /// <summary>The place that is this far ahead. Quarter turns are exact.</summary>
    public UprightPose Forward(double distance)
    {
        var turned = (double)Direction % 360;
        var (sin, cos) = turned switch
        {
            0 => (0.0, 1.0),
            90 or -270 => (1.0, 0.0),
            180 or -180 => (0.0, -1.0),
            270 or -90 => (-1.0, 0.0),
            _ => Math.SinCos(turned * Math.PI / 180)
        };
        return this with { Position = new Vector3((float)(Position.X - sin * distance), Position.Y, (float)(Position.Z - cos * distance)) };
    }

    /// <summary>Where the north side of something looks, whatever other way it is tilted.</summary>
    public static float DirectionOf(Quaternion rotation)
    {
        var north = Pose.Rotate(rotation, new Double3(0, 0, -1));
        if (Math.Abs(north.X) < 1e-9 && Math.Abs(north.Z) < 1e-9)
        {
            return 0; // It looks straight up or down.
        }

        // Rounded, because a quarter turn should be 90 and not 89.99999.
        return (float)Math.Round(Math.Atan2(-north.X, -north.Z) * 180 / Math.PI, 3) + 0f;
    }

    // Vector3.Equals treats nearly equal places as equal. A flow has to give the same result to the last bit.
    public bool Equals(UprightPose other)
    {
        return Exact.Same(Position, other.Position) && Direction.Equals(other.Direction);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Position), Direction);
    }
}

/// <summary>
///     What all things on wires have: a number that says which one it is, and a value that boxes calculate with. For the
///     loops in boxes there is a type for each kind: <see cref="Block" />, <see cref="Cell" />, <see cref="Place" />,
///     <see cref="Number" />, and <see cref="Thing" /> for boxes that do not care.
/// </summary>
public interface IFlowThing<TSelf> where TSelf : struct, IFlowThing<TSelf>
{
    /// <summary>The kind that a port of this type takes.</summary>
    static abstract FlowKind PortKind
    {
        get;
    }

    static abstract TSelf Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose);

    /// <summary>The same with what only a <see cref="Space" /> has.</summary>
    static virtual TSelf Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose, SpaceForm? form)
    {
        return TSelf.Create(flow, kind, id, value, pose);
    }

    FlowKind Kind
    {
        get;
    }

    /// <summary>Which one it is, for as long as the flow runs. Chance depends on it.</summary>
    int Id
    {
        get;
    }

    /// <summary>The number it carries. The last box that calculated something put it there; it starts as 0 or as what was read.</summary>
    double Value
    {
        get;
    }

    UprightPose Pose
    {
        get;
    }

    /// <summary>Null for everything but a <see cref="Space" />.</summary>
    SpaceForm? Form => null;
}

/// <summary>A thing of any kind, for boxes that only look at the value or the place.</summary>
public readonly struct Thing(IFlow flow, FlowKind kind, int id, double value, UprightPose pose, SpaceForm? form = null) : IFlowThing<Thing>
{
    public static FlowKind PortKind => FlowKind.Any;

    public FlowKind Kind { get; } = kind;

    public int Id { get; } = id;

    public double Value { get; } = value;

    public UprightPose Pose => Kind == FlowKind.Cell ? flow.Grid.Info.PoseOf(Id) : form == null ? pose : new UprightPose(form.Pose.Position, 0);

    public SpaceForm? Form => form;

    /// <summary>The cell it is in, or -1 outside of the grid.</summary>
    public int CellId => Kind == FlowKind.Cell ? Id : flow.Grid.Info.CellAt(Pose.Position);

    public static Thing Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose)
    {
        return new Thing(flow, kind, id, value, pose);
    }

    public static Thing Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose, SpaceForm? form)
    {
        return new Thing(flow, kind, id, value, pose, form);
    }
}

/// <summary>A number or a signal.</summary>
public readonly struct Number(int id, double value) : IFlowThing<Number>
{
    /// <summary>A signal.</summary>
    public Number(double value) : this(0, value)
    {
    }

    public static FlowKind PortKind => FlowKind.Number;

    public FlowKind Kind => FlowKind.Number;

    public int Id { get; } = id;

    public double Value { get; } = value;

    public UprightPose Pose => default;

    public static Number Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose)
    {
        return new Number(id, value);
    }
}

/// <summary>A place in the level. Every other thing that is somewhere can go into a port for places.</summary>
public readonly struct Place(int id, double value, UprightPose pose) : IFlowThing<Place>
{
    public static FlowKind PortKind => FlowKind.Place;

    public FlowKind Kind => FlowKind.Place;

    public int Id { get; } = id;

    public double Value { get; } = value;

    public UprightPose Pose { get; } = pose;

    public static Place Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose)
    {
        return new Place(id, value, pose);
    }
}

/// <summary>A cell of the grid.</summary>
public readonly struct Cell(IFlow flow, int id, double value) : IFlowThing<Cell>
{
    public static FlowKind PortKind => FlowKind.Cell;

    public FlowKind Kind => FlowKind.Cell;

    public int Id { get; } = id;

    public double Value { get; } = value;

    public UprightPose Pose => flow.Grid.Info.PoseOf(Id);

    public static Cell Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose)
    {
        return new Cell(flow, id, value);
    }
}

/// <summary>
///     An object of the level. Everything it tells is as it was before this tick, except <see cref="Pose" /> and
///     <see cref="Value" />, which travel with it and may have been changed by boxes on the way.
/// </summary>
public readonly struct Block(IFlow flow, int id, double value, UprightPose pose) : IFlowThing<Block>
{
    public static FlowKind PortKind => FlowKind.Block;

    public FlowKind Kind => FlowKind.Block;

    public int Id { get; } = id;

    public double Value { get; } = value;

    public UprightPose Pose { get; } = pose;

    /// <summary>What is known about it: name, class, material, properties, the box around it.</summary>
    public WorldObject Object => flow.ObjectOf(Id);

    public LevelBounds Bounds => Object.Bounds;

    /// <summary>The space on top of it, as high as the block itself.</summary>
    public FlowSpace Above => Beside(0, 1, 0);

    public FlowSpace Below => Beside(0, -1, 0);

    /// <summary>The space of its own size this many times its size away: <c>Beside(1, 0, 0)</c> is the one to the east.</summary>
    public FlowSpace Beside(int east, int up, int south)
    {
        var bounds = Bounds;
        var by = bounds.Size * new Vector3(east, up, south);
        return new FlowSpace(flow, new LevelBounds(bounds.Min + by, bounds.Max + by), Id, Math.Max(Math.Abs(by.X), Math.Max(Math.Abs(by.Y), Math.Abs(by.Z))));
    }

    /// <summary>The space around it, this far in every direction.</summary>
    public FlowSpace Around(double distance)
    {
        var by = new Vector3((float)distance, (float)distance, (float)distance);
        return new FlowSpace(flow, new LevelBounds(Bounds.Min - by, Bounds.Max + by), Id, distance);
    }

    public static Block Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose)
    {
        return new Block(flow, id, value, pose);
    }
}

/// <summary>A part of the level that a box looks at. Objects count with the box around them, and one that only touches is not in it.</summary>
/// <param name="flow">The call it is used in.</param>
/// <param name="bounds">Where it is.</param>
/// <param name="except">An object that does not count, or -1.</param>
/// <param name="distance">How far it is from the thing that is handled. Compared with <see cref="ReachAttribute" />.</param>
public readonly struct FlowSpace(IFlow flow, LevelBounds bounds, int except, double distance)
{
    public LevelBounds Bounds { get; } = bounds;

    public bool IsEmpty => Blocks.Length == 0;

    /// <summary>The objects in it, in a fixed order.</summary>
    public Block[] Blocks => flow.BlocksIn(Bounds, except, distance);
}
