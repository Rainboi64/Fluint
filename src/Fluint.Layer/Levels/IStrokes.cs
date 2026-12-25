//
// IStrokes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Layer.Levels;

/// <summary>What a brush is set to. The flow decides what a stroke makes: many things that each take a point, or one that takes all of it.</summary>
/// <param name="Spacing">Only for <see cref="StrokeKind.Point" />, like the next two.</param>
public sealed record Brush(
    [Value("The flow that grows what is painted, or a script that says itself what happens while it is held.", ChoicesFrom = "flow")] string Flow = "",
    [Value("What is drawn for it. A flow says which of these it can take.", Title = "Draw")] StrokeKind Kind = StrokeKind.Point,
    [Value("How far apart things are along a stroke.", Min = 0.01, Max = 1000, Step = 0.05, Unit = "m")] float Spacing = 2,
    [Value("How wide a stroke is. 0 puts everything exactly on it.", Min = 0, Max = 1000, Step = 0.05, Unit = "m")] float Width = 0,
    [Value("0 puts things in straight rows, 1 anywhere.", Min = 0, Max = 1, Step = 0.01)] float Chance = 0,
    [Value("Everything stands straight up. Otherwise it leans the way the surface does, also on walls and ceilings.")] bool Upright = false,
    [Value("For a script: how strongly it does what it does.", Min = 0, Max = 1, Step = 0.01)] float Strength = 1);

/// <summary>One stroke of a brush.</summary>
/// <param name="Points">In the world: where was clicked, the line that was drawn, or the corners of the area.</param>
public sealed record Stroke(Brush Brush, ImmutableArray<Vector3> Points)
{
    /// <summary>The most points a stroke can have. One that becomes a line or an area can only have <see cref="GrownFrom.MostPoints" />.</summary>
    public const int MostPoints = 4096;

    /// <summary>The most things one stroke can make.</summary>
    public const int MostThings = 2000;

    /// <summary>For <see cref="StrokeKind.Volume" />, in metres.</summary>
    public float Height
    {
        get;
        init;
    }

    /// <summary>What it is painted on; the points then go to the nearest place there. Null for whatever they touch.</summary>
    public IReadOnlyList<StableId>? On
    {
        get;
        init;
    }

    /// <summary>Of the first thing; the next ones count up. Null for one that nothing with this flow has.</summary>
    public int? Seed
    {
        get;
        init;
    }
}

/// <summary>Something that a stroke makes.</summary>
public readonly record struct Planted(Pose Pose, GrownFrom From, GrownOn On, int Seed);

/// <summary>Works out what a stroke makes. The brush shows it before, and the operation <c>paint</c> builds it, so both always agree.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IStrokes : IModule
{
    /// <exception cref="LevelEditException">The flow does not take this kind of stroke, or the stroke makes nothing or too much.</exception>
    ImmutableArray<Planted> Plan(LevelDocument document, Stroke stroke);

    /// <summary>Everything that can be painted on with a flow: what is visible, but not what the same flow has grown, or each stroke would climb onto the last one.</summary>
    ISurface SurfaceFor(LevelDocument document, string flow);

    /// <summary>Whether it is a part of <see cref="SurfaceFor" />.</summary>
    bool CanPaintOn(LevelDocument document, StableId thing, string flow);
}
