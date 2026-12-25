//
// IScriptRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Scripts;

/// <summary>Checks scripts and starts them on levels. Once started, <see cref="IRunPlayer" /> pauses, steps and stops them like flows.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptRunner : IModule
{
    /// <summary>The boxes there are now: the language, C#, and the functions of all scripts in the project.</summary>
    IReadOnlyList<ScriptBoxInfo> GetBoxes();

    /// <summary>Everything that is wrong with a script. Without an error it can be started, or grown.</summary>
    /// <exception cref="LevelEditException">It cannot be read.</exception>
    IReadOnlyList<ScriptProblem> Check(string path);

    /// <summary>The same for one that is not saved.</summary>
    IReadOnlyList<ScriptProblem> Check(string path, ScriptDocument script);

    /// <summary>The same for one that is being drawn, with the pins of its boxes. It does not try to grow it, so it is fast enough after every change.</summary>
    ScriptReading Read(string path, ScriptDocument script);

    /// <param name="session">Who starts it.</param>
    /// <param name="start">How, and with which settings.</param>
    /// <param name="script">The script itself, when it is not saved. Otherwise it is read from the path in <paramref name="start" />.</param>
    /// <exception cref="LevelEditException">It has errors, or another run has the name.</exception>
    RunStatus Start(LevelSession session, RunStart start, ScriptDocument? script = null);

    /// <summary>Gives the run new rules, from the next moment on.</summary>
    /// <param name="run">Which run.</param>
    /// <param name="script">The changed script, or null to read its file again.</param>
    RunStatus Change(RunTarget run, ScriptDocument? script = null);

    /// <summary>
    ///     Which way the run went for one cell and one object, and what the values were. Ask again on every frame: it is only written down while
    ///     somebody asks, and the run is the same in any case.
    /// </summary>
    /// <returns>Null when there is no run, or nothing has happened since somebody began to look there. A run that is paused has to take a step first.</returns>
    ScriptTrace? Watch(RunTarget run, ScriptWatch watch);
}

/// <summary>Prepares scripts that grow living things, for <see cref="IGrowthCalculator" />.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptGrowth : IModule
{
    /// <inheritdoc cref="IGrowthCalculator.FingerprintOf" />
    string FingerprintOf(string path);

    /// <inheritdoc cref="IGrowthCalculator.SettingsOf" />
    PropertyMap SettingsOf(string path);

    /// <inheritdoc cref="IGrowthCalculator.TakesOf" />
    ImmutableArray<StrokeKind> TakesOf(string path);

    /// <exception cref="LevelEditException">It cannot grow.</exception>
    IGrowingSimulation Prepare(GrowthStart start, RunLimits limits, CancellationToken stopping);
}
