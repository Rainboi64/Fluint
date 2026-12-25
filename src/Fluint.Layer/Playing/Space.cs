//
// Space.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>What a <see cref="Space" /> has more than other things. It never changes, so many wires can share one.</summary>
/// <param name="pose">The middle of its underside, and how it is turned and tilted. Up is its own Y axis.</param>
/// <param name="size">Its width, height and depth along its own axes, in metres.</param>
/// <param name="name">The way to it.</param>
public sealed class SpaceForm(Pose pose, Vector3 size, PieceName name)
{
    public Pose Pose => pose;

    public Vector3 Size => size;

    public PieceName Name => name;

    /// <summary>From the name, so that chance is the same for it however many others there are.</summary>
    public int Id
    {
        get;
    } = Number(name.Path);

    private static int Number(string text)
    {
        var number = 2166136261;
        foreach (var letter in text)
        {
            number = (number ^ letter) * 16777619;
        }

        return (int)(number & int.MaxValue);
    }
}

/// <summary>
///     A room that something can grow in: a place that can be tilted, with a size and a name. Every helper gives a new one, and
///     those that cut or sprout keep the name, so <c>space.Slice(LevelAxis.Y, 5)</c> is followed by <see cref="Named" />.
/// </summary>
public readonly struct Space(SpaceForm form, double value = 0) : IFlowThing<Space>
{
    public Space(Pose pose, Vector3 size, PieceName name, double value = 0) : this(new SpaceForm(pose, size, name), value)
    {
    }

    public static FlowKind PortKind => FlowKind.Space;

    public FlowKind Kind => FlowKind.Space;

    public int Id => Form.Id;

    public double Value { get; } = value;

    public SpaceForm Form { get; } = form;

    SpaceForm IFlowThing<Space>.Form => Form;

    /// <summary>Only where it is. <see cref="Place" /> has the tilt.</summary>
    public UprightPose Pose => new(Form.Pose.Position, 0);

    public Pose Place => Form.Pose;

    public Vector3 Size => Form.Size;

    public PieceName Name => Form.Name;

    /// <summary>
    ///     The same with one more step in its name. Spaces that come out of the same one need different names; what a person
    ///     changes by hand is found by them. So number them by what they are and not by how many there were before.
    /// </summary>
    public Space Named(string step, int? number = null)
    {
        return new Space(Place, Size, Name.Child(step, number), Value);
    }

    public Space With(double value)
    {
        return new Space(Form, value);
    }

    /// <summary>The same place with another size.</summary>
    public Space Sized(Vector3 size)
    {
        return new Space(Place, size, Name, Value);
    }

    /// <summary>Another place, given relative to this one: X to its right, Y up, Z towards its front.</summary>
    public Space At(Vector3 offset)
    {
        return new Space(Place.ToWorld(Levels.Pose.At(offset)), Size, Name, Value);
    }

    /// <summary>Turned about its own up direction and then leaning over to where it looks. In degrees; 0 looks north, 90 west.</summary>
    public Space Turned(double turn, double lean = 0)
    {
        var turned = Levels.Pose.About(LevelAxis.Y, turn) * Levels.Pose.About(LevelAxis.X, -lean);
        return new Space(Place.ToWorld(new Pose(Vector3.Zero, turned)), Size, Name, Value);
    }

    /// <summary>Cuts it into this many equal parts along one of its own axes, the lowest first.</summary>
    public IReadOnlyList<Space> Slice(LevelAxis axis, int parts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(parts, 1);
        var (space, along) = (this, axis.ToVector());
        var step = Vector3.Dot(Size, along) / parts;
        var size = Size + along * (step - Vector3.Dot(Size, along));
        return [.. Enumerable.Range(0, parts).Select(part => space.At(along * (axis == LevelAxis.Y ? step * part : step * (part - (parts - 1) / 2f))).Sized(size))];
    }

    static Space IFlowThing<Space>.Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose)
    {
        throw new InvalidOperationException("A space needs its form.");
    }

    static Space IFlowThing<Space>.Create(IFlow flow, FlowKind kind, int id, double value, in UprightPose pose, SpaceForm? form)
    {
        return new Space(form!, value);
    }
}
