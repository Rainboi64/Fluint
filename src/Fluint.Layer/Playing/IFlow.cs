//
// IFlow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>What a box sees and can do while it runs. Valid until <see cref="IFlowNode.Run" /> returns.</summary>
public interface IFlow
{
    /// <summary>The time in the flow, in seconds since its start.</summary>
    double Time
    {
        get;
    }

    /// <summary>The settings of this box. <see cref="FlowNode{TSettings}" /> hands them over with their type.</summary>
    object Settings
    {
        get;
    }

    /// <summary>The grid as it was before this tick.</summary>
    /// <exception cref="ScriptException">The flow has none.</exception>
    ICellGrid Grid
    {
        get;
    }

    /// <summary>Changes the level and the grid, when every box of this tick is done. Needs <see cref="ChangesLevelAttribute" />.</summary>
    IFlowChanges Change
    {
        get;
    }

    /// <summary>What a living object grows from, or null when the flow runs on a level.</summary>
    GrownFrom? GrownFrom
    {
        get;
    }

    /// <summary>
    ///     The nearest place on what the object grows on. It works the same for the top of something, its sides and its underside.
    ///     When it grows on nothing, that is the point itself, and up.
    /// </summary>
    /// <param name="point">Relative to the object, like the place of a <see cref="Space" />.</param>
    SurfacePoint On(Vector3 point);

    /// <summary>The same, but only straight ahead or behind: with up, the place above or below that can be stood on.</summary>
    /// <returns>Null when nothing is there. When it grows on nothing, the point itself.</returns>
    SurfacePoint? On(Vector3 point, Vector3 along);

    /// <summary>Set when the run is stopped. Only a box that calculates for long in one call has to look.</summary>
    CancellationToken Stopping
    {
        get;
    }

    /// <summary>What arrived at a port.</summary>
    FlowBatch Input(string port);

    /// <summary>Where to send what goes out through a port. In a loop over many things, get it once before the loop.</summary>
    FlowOutput Output(string port);

    /// <summary>Sends something that arrives later. Use <see cref="FlowExtensions.After" />.</summary>
    void SendLater(string port, double seconds, FlowKind kind, int id, double value, in UprightPose pose, SpaceForm? form = null);

    /// <summary>Calls this box again after this time, also when nothing arrives.</summary>
    void WakeAfter(double seconds);

    /// <summary>
    ///     Chance: a number from 0 up to but not including 1. It is calculated from the seed, the time, the box, the thing and
    ///     <paramref name="draw" />, so asking twice gives the same answer; use another <paramref name="draw" /> for a second one.
    /// </summary>
    double Random(int id, int draw = 0);

    /// <summary>An object by the number of its thing, as it was before this tick.</summary>
    WorldObject ObjectOf(int id);

    /// <summary>The objects in a part of the level, in a fixed order. <see cref="Block.Around" /> and the like are shorter.</summary>
    /// <param name="bounds">Where to look. An object that only touches is not in it.</param>
    /// <param name="except">An object to leave out, or -1.</param>
    /// <param name="distance">How far this is from the thing that is handled, to compare with the reach of the box.</param>
    Block[] BlocksIn(LevelBounds bounds, int except, double distance);
}

/// <summary>
///     How a box changes the level and the grid. Nothing happens at once: all changes of a tick are collected and carried out
///     together, so every box of the tick still sees the old state.
/// </summary>
/// <remarks>When two want something different for the same thing or the same place, the seed decides.</remarks>
public interface IFlowChanges
{
    /// <summary>
    ///     Writes a layer of the grid: <c>flow.Change.Cells("heat").Send(cell, 5)</c>. Whole numbers are rounded and kept in the
    ///     range of the layer.
    /// </summary>
    FlowOutput Cells(string layer);

    /// <summary>Moves and turns an object.</summary>
    /// <param name="block">Which one.</param>
    /// <param name="pose">Where to.</param>
    /// <param name="needsRoom">
    ///     Only when nothing was there before the tick. If several want the same place, one gets it and the others stay.
    /// </param>
    void Move(int block, UprightPose pose, bool needsRoom);

    void Remove(int block);

    /// <summary>Changes the material, for all faces.</summary>
    void SetMaterial(int block, string material);

    /// <summary>Changes the class of an entity, such as <c>light</c>.</summary>
    void SetClass(int block, string className);

    /// <summary>Changes a property. An object without a class gets the class <c>thing</c>, because only entities have properties.</summary>
    void SetProperty(int block, string property, double value);

    /// <summary>Makes a new block.</summary>
    void Place(WorldShape shape);

    /// <summary>
    ///     Says what this box shows now: blocks it made earlier that are not in the list disappear, the same ones stay, new ones
    ///     are made. Once per tick.
    /// </summary>
    void Show(IReadOnlyList<WorldShape> shapes);

    /// <summary>
    ///     Makes a piece of a living object, which fills this space. Needs <see cref="GrowsAttribute" />. The name of the space is the
    ///     name of the piece.
    /// </summary>
    /// <param name="space">Where, and how large.</param>
    /// <param name="material">The material of a box, or empty.</param>
    /// <param name="prefab">A prefab to put there instead of a box, or empty. It is stretched as if it were a cube of a metre.</param>
    void Grow(in Space space, string material, string prefab = "");
}

/// <summary>A block to be made.</summary>
/// <param name="Pose">The middle of it, and how it is turned.</param>
/// <param name="Size">In metres. Zero makes an entity, which is a point; it needs a class.</param>
/// <param name="Material">The material, or empty.</param>
/// <param name="Class">A class such as <c>light</c>, or empty for a plain block.</param>
/// <param name="NeedsRoom">Only when nothing was there before the tick, and only one of several that want the same place.</param>
/// <remarks>Compares exactly, because what is shown stays the same object as long as it looks the same.</remarks>
public readonly record struct WorldShape(UprightPose Pose, Vector3 Size, string Material, string Class = "", bool NeedsRoom = false)
{
    /// <summary>How it is turned when that is more than a direction, which <see cref="Pose" /> has too. Null for a block that stands upright.</summary>
    public Quaternion? Turn
    {
        get;
        init;
    }

    /// <summary>A prefab to put a copy of there instead of a block, or empty. Its origin comes to the place, and the size does not count. The player has to know it, see <see cref="IPlaySource.Prefabs" />.</summary>
    public string Prefab
    {
        get => field ?? "";
        init;
    }

    public PropertyMap Properties
    {
        get => field ?? PropertyMap.Empty;
        init;
    }

    public bool Equals(WorldShape other)
    {
        return Prefab == other.Prefab && Properties.Equals(other.Properties) && (Turn is { } turn ? other.Turn is { } otherTurn && Exact.Same(turn, otherTurn) : other.Turn == null) && Pose.Equals(other.Pose) && Exact.Same(Size, other.Size) && Material == other.Material && Class == other.Class && NeedsRoom == other.NeedsRoom;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Pose, Exact.Hash(Size), Material, Class, Prefab);
    }
}

/// <summary>An object while a flow runs. It never changes; a changed object is a new one with the same number.</summary>
public sealed record WorldObject
{
    /// <summary>The number of its things. Objects that were in the level at the start come first, oldest first.</summary>
    public required int Number
    {
        get;
        init;
    }

    public required string Name
    {
        get;
        init;
    }

    public string Class
    {
        get;
        init;
    } = "";

    /// <summary>The material of its first face, or empty for an entity without a shape.</summary>
    public string Material
    {
        get;
        init;
    } = "";

    public PropertyMap Properties
    {
        get;
        init;
    } = PropertyMap.Empty;

    /// <summary>For a copy that was made while something plays: of which prefab. Otherwise empty.</summary>
    public string Prefab
    {
        get;
        init;
    } = "";

    /// <summary>For something in a copy of a prefab whose parts are known one by one: the number of the copy. It can only be seen from inside of that. Otherwise null.</summary>
    public int? In
    {
        get;
        init;
    }

    /// <summary>The group it is in, or empty.</summary>
    public string Group
    {
        get;
        init;
    } = "";

    public required UprightPose Pose
    {
        get;
        init;
    }

    /// <summary>The box around it when it is at zero and looks in <see cref="ShapeDirection" />.</summary>
    public required LevelBounds Shape
    {
        get;
        init;
    }

    public float ShapeDirection
    {
        get;
        init;
    }

    /// <summary>How it is turned, with every tilt.</summary>
    public Quaternion Turn
    {
        get;
        init;
    } = Quaternion.Identity;

    /// <summary>How it was turned when <see cref="Shape" /> was measured. Null when it has only been turned about the axis up since, so that <see cref="ShapeDirection" /> says enough.</summary>
    public Quaternion? ShapeTurn
    {
        get;
        init;
    }

    /// <summary>Where it is, with every tilt.</summary>
    public Pose Place => new(Pose.Position, Turn);

    /// <summary>The box of the flow that made it, or null when it was in the level at the start.</summary>
    public string? MadeBy
    {
        get;
        init;
    }

    /// <summary>
    ///     The box around it in the level. For an object that was turned by something else than a quarter turn it can be larger
    ///     than needed.
    /// </summary>
    public LevelBounds Bounds
    {
        get
        {
            if (ShapeTurn is { } before)
            {
                return Tilted(Turn * Quaternion.Conjugate(before));
            }

            var turn = Math.Abs((double)Pose.Direction - ShapeDirection) % 180;
            if (turn == 0)
            {
                var half = Math.Abs((double)Pose.Direction - ShapeDirection) % 360 == 0 ? 1 : -1;
                var (a, b) = (Shape.Min * new Vector3(half, 1, half), Shape.Max * new Vector3(half, 1, half));
                return new LevelBounds(Vector3.Min(a, b) + Pose.Position, Vector3.Max(a, b) + Pose.Position);
            }

            var radians = (Pose.Direction - ShapeDirection) * Math.PI / 180;
            var (sin, cos) = turn == 90 ? (Math.Sign(Math.Sin(radians)), 0) : Math.SinCos(radians);
            var center = Shape.Center;
            var size = Shape.Size * 0.5f;
            var x = center.X * cos + center.Z * sin;
            var z = center.Z * cos - center.X * sin;
            var wide = Math.Abs(cos) * size.X + Math.Abs(sin) * size.Z;
            var deep = Math.Abs(sin) * size.X + Math.Abs(cos) * size.Z;
            return new LevelBounds(new Vector3((float)(x - wide), Shape.Min.Y, (float)(z - deep)) + Pose.Position,
                new Vector3((float)(x + wide), Shape.Max.Y, (float)(z + deep)) + Pose.Position);
        }
    }

    private LevelBounds Tilted(Quaternion turn)
    {
        var least = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var most = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (var corner = 0; corner < 8; corner++)
        {
            Double3 at = new Vector3((corner & 1) == 0 ? Shape.Min.X : Shape.Max.X, (corner & 2) == 0 ? Shape.Min.Y : Shape.Max.Y, (corner & 4) == 0 ? Shape.Min.Z : Shape.Max.Z);
            var turned = Levels.Pose.Rotate(turn, at).ToVector3();
            (least, most) = (Vector3.Min(least, turned), Vector3.Max(most, turned));
        }

        return new LevelBounds(least + Pose.Position, most + Pose.Position);
    }

    /// <summary>A property as a number: <c>true</c> is 1, and what is missing or is no number is the default.</summary>
    public double NumberOf(string property, double otherwise = 0)
    {
        return Properties[property] switch
        {
            null => otherwise,
            "true" => 1,
            "false" => 0,
            var text => double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : otherwise
        };
    }
}

/// <summary>Sends things that arrive later.</summary>
public readonly struct FlowLater(IFlow flow, double seconds)
{
    public void Send<T>(string port, in T thing) where T : struct, IFlowThing<T>
    {
        flow.SendLater(port, seconds, thing.Kind, thing.Id, thing.Value, thing.Pose, thing.Form);
    }
}

/// <summary>The words a box is written with.</summary>
public static class FlowExtensions
{
    /// <summary>The things that arrived at a port, for <c>foreach</c>.</summary>
    /// <typeparam name="T">The type of the port, or <see cref="Thing" />, which fits all.</typeparam>
    public static FlowReader<T> Read<T>(this IFlow flow, string port) where T : struct, IFlowThing<T>
    {
        var batch = flow.Input(port);
        return batch.Count == 0 || T.PortKind == FlowKind.Any || T.PortKind == batch.Kind
            ? new FlowReader<T>(flow, batch)
            : throw new ScriptException(port, $"The port \"{port}\" has {batch.Kind} and not {T.PortKind}.", "This is a mistake in the box.");
    }

    /// <summary>Sends a thing out through a port. It arrives at the next box in the same tick.</summary>
    public static void Send<T>(this IFlow flow, string port, in T thing) where T : struct, IFlowThing<T>
    {
        flow.Output(port).Send(thing);
    }

    /// <summary>
    ///     Something that happens later: <c>flow.After(1.3).Send("out", block)</c>. That is how a thing has a clock of its own. Time
    ///     is counted in millionths of a second, so things that are sent to the same moment really meet there.
    /// </summary>
    public static FlowLater After(this IFlow flow, double seconds)
    {
        return new FlowLater(flow, seconds);
    }
}
