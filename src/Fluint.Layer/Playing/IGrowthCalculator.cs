//
// IGrowthCalculator.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Playing;

/// <summary>Calculates a script from beginning to end, without a level and without a clock. That is how living objects grow.</summary>
/// <remarks>The limits are those of <see cref="IRunPlayer" />. It can be called from any thread.</remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IGrowthCalculator : IModule
{
    /// <summary>What a script consists of right now, as a short text: its file, the functions of others that it calls, and the code of the boxes.</summary>
    /// <exception cref="LevelEditException">A file is missing or damaged.</exception>
    string FingerprintOf(string path);

    /// <summary>The settings a script has, with the defaults.</summary>
    /// <exception cref="LevelEditException">The file is missing or damaged.</exception>
    PropertyMap SettingsOf(string path);

    /// <summary>What a script grows from.</summary>
    /// <exception cref="LevelEditException">The file is missing or damaged.</exception>
    ImmutableArray<StrokeKind> TakesOf(string path);

    /// <param name="start">What to calculate.</param>
    /// <param name="show">Called now and then from another thread with what there is so far and a guess from 0 to 1 of how far it is.</param>
    /// <param name="stopping">Gives it up.</param>
    /// <exception cref="LevelEditException">The script cannot run.</exception>
    /// <exception cref="ScriptException">A box failed or a limit was reached.</exception>
    /// <exception cref="OperationCanceledException">It was given up, also because a module in use is being replaced. Then it can be tried again.</exception>
    GrowthResult Grow(GrowthStart start, Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping);

    /// <summary>The same for whoever does it in the background, step by step.</summary>
    /// <inheritdoc cref="Grow" />
    IGrowing Begin(GrowthStart start, Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping);
}

/// <summary>Something that is being calculated. Throwing it away gives it up.</summary>
public interface IGrowing : IDisposable
{
    /// <summary>Null until it is done.</summary>
    GrowthResult? Result
    {
        get;
    }

    /// <summary>Goes on for a moment.</summary>
    /// <returns>Whether there is more to do. When not, there is a <see cref="Result" />.</returns>
    /// <remarks>Throws what <see cref="IGrowthCalculator.Grow" /> throws.</remarks>
    bool GoOn();
}

public sealed record GrowthStart(string Path, int Seed, PropertyMap Settings, GrownFrom From)
{
    /// <summary>The script itself, when it is not saved.</summary>
    public Scripts.ScriptDocument? Script
    {
        get;
        init;
    }

    /// <summary>What it grows on, relative to it. Null when it grows on nothing.</summary>
    public ISurface? On
    {
        get;
        init;
    }

    /// <summary>How many cores to use. Null for the setting of the person. It never changes the result.</summary>
    public int? Cores
    {
        get;
        init;
    }

    public RunLimits? Limits
    {
        get;
        init;
    }
}

/// <param name="Pieces">All of them, each with a name of its own.</param>
/// <param name="Warnings">Boxes that gave several pieces the same name. Those were numbered, and the numbers can change with every setting.</param>
public sealed record GrowthResult(ImmutableArray<Piece> Pieces, IReadOnlyList<ScriptProblem> Warnings)
{
    /// <summary>See <see cref="Growth.Asked" />.</summary>
    public ImmutableArray<SurfaceQuestion> Asked
    {
        get;
        init;
    } = [];
}
