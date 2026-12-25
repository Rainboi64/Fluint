//
// MapCatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>What kind of place the mouse has caught.</summary>
public enum CatchKind
{
    /// <summary>A corner, or the end of a line.</summary>
    Corner,

    /// <summary>The middle of an edge.</summary>
    Middle,

    /// <summary>The centre of a face, a circle or an arc, or where a thing is that has no size.</summary>
    Center,

    /// <summary>Where two lines cross. In a flat view also where they only do so as seen from there.</summary>
    Crossing,

    /// <summary>Somewhere on an edge.</summary>
    Edge,

    /// <summary>In line with an edge at the point where one began.</summary>
    Along,

    /// <summary>At a right angle to an edge at the point where one began.</summary>
    Square,

    /// <summary>On a line or plane that a module has for this, see <see cref="ICatchSource" />.</summary>
    Guide
}

/// <summary>A place in the level that is near the mouse and that one probably means. See <see cref="IMapContext.Catch" />.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="At">Where that is in the level.</param>
/// <param name="Point">What follows from it for what is placed: the same, or the nearest point that <see cref="CatchOptions" /> allow.</param>
public readonly record struct MapCatch(CatchKind Kind, Vector3 At, Vector3 Point)
{
    /// <summary>The object it is on, or <see cref="StableId.None" />.</summary>
    public StableId Id
    {
        get;
        init;
    }

    /// <summary>For a block: which corner, edge or face it is, or is the middle of.</summary>
    public SolidElement? Element
    {
        get;
        init;
    }

    /// <summary>The line it is on, for all kinds that have one.</summary>
    public (Vector3 From, Vector3 To)? Line
    {
        get;
        init;
    }

    /// <summary>For the centre of a circle or an arc: how large that is. Otherwise 0.</summary>
    public float Radius
    {
        get;
        init;
    }

    /// <summary>For the centre of a face or a circle: away from it, with length 1.</summary>
    public Vector3 Direction
    {
        get;
        init;
    }

    /// <summary>What to write beside it instead of the usual word for its kind.</summary>
    public string? Word
    {
        get;
        init;
    }

    /// <summary>Whether it is one point, and not any on a line.</summary>
    public bool IsPoint => Kind is CatchKind.Corner or CatchKind.Middle or CatchKind.Center or CatchKind.Crossing;
}

/// <summary>What <see cref="IMapContext.Catch" /> has to know about what is placed or moved.</summary>
public sealed record CatchOptions
{
    /// <summary>Objects that do not count, because they are what is moved.</summary>
    public IReadOnlySet<StableId>? Except
    {
        get;
        init;
    }

    /// <summary>Corners of a block that do not count, with the edges and faces they are on.</summary>
    public (StableId Block, IReadOnlySet<int> Corners)? ExceptCorners
    {
        get;
        init;
    }

    /// <summary>The point has to be in this plane. What is not in it counts in a flat view, as seen from there.</summary>
    public (Vector3 Point, Vector3 Normal)? Plane
    {
        get;
        init;
    }

    /// <summary>The point has to be on this line, as when a face is pulled out: it then goes as far as what is caught.</summary>
    public (Vector3 Point, Vector3 Direction)? Line
    {
        get;
        init;
    }

    /// <summary>With <see cref="Line" />: where the thing would be without this. What is far away from there on the screen is not meant.</summary>
    public Vector3? Near
    {
        get;
        init;
    }

    /// <summary>Where a line began that is drawn to the mouse. Then directions along and square to the edges there are caught too.</summary>
    public Vector3? From
    {
        get;
        init;
    }

    /// <summary>Whether it also counts while snapping is switched off, because pointing at such places is what the tool is for.</summary>
    public bool Always
    {
        get;
        init;
    }

    /// <summary>Whether only points count, and no place on a line.</summary>
    public bool PointsOnly
    {
        get;
        init;
    }
}

/// <summary>Has more places in the views of the map editor that the mouse can catch, such as lines that are only there for that. Every class that implements this is found by the module scan.</summary>
[Initialization(InitializationMethod.Instanced)]
public interface ICatchSource : IModule
{
    /// <summary>Names them. Asked for on every frame in which something is placed, so it is quick.</summary>
    void Collect(IMapContext context, ICatchCollector into);
}

/// <summary>Takes what an <see cref="ICatchSource" /> has.</summary>
public interface ICatchCollector
{
    /// <summary>The view it is for. What cannot be seen there need not be named.</summary>
    MapView View
    {
        get;
    }

    /// <summary>One place.</summary>
    void Point(CatchKind kind, Vector3 at, StableId id, string? word = null);

    /// <summary>A line, which goes on without end when <paramref name="isEndless" />.</summary>
    void Line(Vector3 from, Vector3 to, bool isEndless, StableId id, string? word = null);

    /// <summary>A plane. In a flat view that looks along it, it is a line; elsewhere it is caught where edges go through it.</summary>
    void Plane(Vector3 point, Vector3 normal, StableId id, string? word = null);
}
