//
// IScriptRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Scripts;

/// <summary>Checks scripts and starts them on levels. Once started, <see cref="IFlowPlayer" /> pauses, steps and stops them like flows.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptRunner : IModule
{
    /// <summary>The boxes there are now: the language, C#, and the functions of all scripts in the project.</summary>
    IReadOnlyList<ScriptBoxInfo> GetBoxes();

    /// <summary>Everything that is wrong with a script. Without an error it can be started, or grown.</summary>
    /// <exception cref="LevelEditException">It cannot be read.</exception>
    IReadOnlyList<FlowProblem> Check(string path);

    /// <summary>The same for one that is not saved.</summary>
    IReadOnlyList<FlowProblem> Check(string path, ScriptDocument script);

    /// <summary>The same for one that is being drawn, with the pins of its boxes. It does not try to grow it, so it is fast enough after every change.</summary>
    ScriptReading Read(string path, ScriptDocument script);

    /// <param name="session">Who starts it.</param>
    /// <param name="start">How, and with which settings.</param>
    /// <param name="script">The script itself, when it is not saved. Otherwise it is read from the path in <paramref name="start" />.</param>
    /// <exception cref="LevelEditException">It has errors, or something is running on this level already.</exception>
    FlowStatus Start(LevelSession session, FlowStart start, ScriptDocument? script = null);

    /// <summary>Gives the run new rules, from the next moment on.</summary>
    /// <param name="level">Which run.</param>
    /// <param name="script">The changed script, or null to read its file again.</param>
    FlowStatus Change(LevelDocument level, ScriptDocument? script = null);

    /// <summary>
    ///     Which way the run went for one cell and one object, and what the values were. Ask again on every frame: it is only written down while
    ///     somebody asks, and the run is the same in any case.
    /// </summary>
    /// <returns>Null when there is no run, or nothing has happened since somebody began to look there. A run that is paused has to take a step first.</returns>
    ScriptTrace? Watch(LevelDocument level, ScriptWatch watch);
}

/// <summary>Prepares scripts that grow living things, for <see cref="IFlowCalculator" />.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IScriptGrowth : IModule
{
    /// <inheritdoc cref="IFlowCalculator.FingerprintOf" />
    string FingerprintOf(string path);

    /// <inheritdoc cref="IFlowCalculator.SettingsOf" />
    PropertyMap SettingsOf(string path);

    /// <inheritdoc cref="IFlowCalculator.TakesOf" />
    ImmutableArray<StrokeKind> TakesOf(string path);

    /// <exception cref="LevelEditException">It cannot grow.</exception>
    IFlowGrowing Prepare(FlowGrowth start, FlowLimits limits, CancellationToken stopping);
}
