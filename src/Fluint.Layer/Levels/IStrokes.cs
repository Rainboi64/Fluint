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

/// <summary>What the brush of the map editor is set to.</summary>
public sealed record Brush(
    [Value("The prefab that is painted.", ChoicesFrom = "prefab")] string Prefab = "",
    [Value("How far apart copies are along a stroke.", Min = 0.01, Max = 1000, Step = 0.05, Unit = "m")] float Spacing = 2,
    [Value("How wide a stroke is. 0 puts everything exactly on it.", Min = 0, Max = 1000, Step = 0.05, Unit = "m")] float Width = 0,
    [Value("0 puts copies in straight rows, 1 anywhere.", Min = 0, Max = 1, Step = 0.01)] float Chance = 0,
    [Value("Everything stands straight up. Otherwise it leans the way the surface does, also on walls and ceilings.")] bool Upright = false);

/// <summary>One stroke with a brush.</summary>
/// <param name="Brush">What it paints, and how.</param>
/// <param name="Points">Where it goes, in the world. One point plants one copy.</param>
public sealed record Stroke(Brush Brush, ImmutableArray<Vector3> Points)
{
    /// <summary>The most points a stroke can have.</summary>
    public const int MostPoints = 4096;

    /// <summary>The most copies one stroke can make.</summary>
    public const int MostThings = 2000;

    /// <summary>What it is painted on; the points then go to the nearest place there. Null for whatever they touch.</summary>
    public IReadOnlyList<StableId>? On
    {
        get;
        init;
    }

    /// <summary>For <see cref="Brush.Chance" />: another number puts everything elsewhere. Follows from where the stroke begins when null.</summary>
    public int? Seed
    {
        get;
        init;
    }
}

/// <summary>Works out what a stroke with the brush makes. The preview and the operation <c>paint</c> both ask it, so they show and do the same.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IStrokes : IModule
{
    /// <summary>Where the copies go.</summary>
    /// <exception cref="LevelEditException">The stroke makes nothing or too much, or a setting is out of its range.</exception>
    ImmutableArray<Pose> Plan(LevelDocument document, Stroke stroke);

    /// <summary>Everything that can be painted on with a prefab: what is visible, but no copies of the same prefab, or each stroke would climb onto the last one.</summary>
    ISurface SurfaceFor(LevelDocument document, string prefab);

    /// <summary>Whether it is a part of <see cref="SurfaceFor" />.</summary>
    bool CanPaintOn(LevelDocument document, StableId thing, string prefab);
}
