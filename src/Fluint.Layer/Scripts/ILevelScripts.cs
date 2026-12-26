//
// ILevelScripts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Scripts;

/// <summary>Runs the scripts of all objects while a level plays. <see cref="ILevelRunner" /> has Play, Pause and Stop. Nothing it does is ever in the level: Stop puts everything back.</summary>
/// <remarks>
///     <para>
///         <b>Order.</b> Time goes in the steps of the level's clock. In each, all scripts first calculate, from how everything was before. Then what they want is carried out,
///         script by script: in the order of the objects in the level, in a copy of a prefab in the order of the prefab, on one object in the order of its
///         list. So the later one counts when two change the same thing, always the same one, on any number of cores.
///     </para>
///     <para>
///         <b>Copies.</b> A script in a prefab sees and moves the objects of its own copy, and everything outside of copies. What is in other copies it cannot reach. It can
///         tell them something.
///     </para>
///     <para>
///         <b>Shared values.</b> A variable that belongs to the level is the same one for all scripts that name it, also in copies. All of them see what it was before the moment. At its end first
///         everybody's settings are carried out, in the order above, so the last one counts; then everything that was added is added up on top of that; then the limits of the
///         value count. So two that add do not have to know of each other.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelScripts : IModule, IMover
{
    /// <summary>All scripts on objects of the level and in its copies, and what is wrong with them.</summary>
    ActorReport Inspect(LevelDocument document);

    /// <summary>The settings that can be set on an object: those of its own scripts, and on a copy of a prefab those of the scripts in it as well.</summary>
    /// <remarks>What cannot be read has none here. <see cref="Inspect" /> says what is wrong with it.</remarks>
    IReadOnlyList<ActorSetting> SettingsOf(LevelDocument document, Entity entity);

    /// <summary>The settings that a script has. None when it cannot be read.</summary>
    IReadOnlyList<ScriptVariable> SettingsIn(string path);

    /// <summary>Whether a script can be on an object, with these settings.</summary>
    /// <returns>What is wrong with the script itself, so that it does not run yet.</returns>
    /// <exception cref="LevelEditException">There is no such script, or it has not these settings.</exception>
    IReadOnlyList<ScriptProblem> Check(string path, PropertyMap settings);

    /// <summary>The scripts of the project that have an event for a kind of signal, such as <see cref="ScriptSignal.Held" /> for those that can be a brush.</summary>
    IReadOnlyList<string> ThatHear(string signal);

    /// <summary>Whether a script is on an object of the level, or on one in a copy of a prefab.</summary>
    bool IsOn(LevelDocument document, string path);

    /// <summary>Whether any script is on an object of the level, or on one in a copy of a prefab. Cheap enough to ask for every picture.</summary>
    bool HasAny(LevelDocument document);

    /// <summary>All scripts of the level that listen to the keyboard, on its objects and in its copies, in their order. Found out without running them.</summary>
    IReadOnlyList<KeyListener> ListenersIn(LevelDocument document);

    /// <summary>
    ///     The keys that do something when a thing is taken over: those of the scripts on it, on its machine, and on the groups around it. A script says them itself, in its
    ///     boxes or as a setting. While the level plays, what scripts have made can be asked for too.
    /// </summary>
    /// <returns>Null when no script there listens to the keyboard.</returns>
    IReadOnlyList<Key>? KeysOf(LevelDocument document, MotionId what);

    /// <summary>What scripts have made while the level plays, and which of its objects they have moved, removed or changed. Nothing when it is stopped.</summary>
    IReadOnlyList<StageChange> ChangesIn(LevelDocument document);

    /// <summary>The values that belong to the level, those that it has and those that its scripts bring, each with everybody who reads or changes it. Sorted by name.</summary>
    IReadOnlyList<SharedValueReport> ValuesOf(LevelDocument document);

    /// <summary>The grids that belong to the level, those that it has and those that its scripts bring. Sorted by name.</summary>
    IReadOnlyList<SharedGrid> GridsOf(LevelDocument document);

    /// <summary>Which way a script went while the level plays, as <see cref="IScriptRunner.Watch" /> says it for a run.</summary>
    /// <param name="document">The level.</param>
    /// <param name="path">The script.</param>
    /// <param name="on">The object it is on, or a copy that this is in. When it is on none of them, the first in the level that has it is meant.</param>
    /// <param name="watch">For an event that runs for every cell or object.</param>
    /// <returns>Null when the level is stopped, or nothing has happened since somebody began to look.</returns>
    ScriptTrace? Watch(LevelDocument document, string path, StableId on, ScriptWatch watch);

    /// <summary>Tells scripts something from outside, in the next step. Nothing happens when the level does not play.</summary>
    /// <param name="document">The level.</param>
    /// <param name="signal">What.</param>
    /// <param name="to">An object, a group or a copy of a prefab of the level. Null for whoever the signal itself says.</param>
    void Tell(LevelDocument document, ScriptSignal signal, StableId? to = null);

    /// <summary>Holds a script as a brush while the level plays. It stays until the level stops, with its own variables.</summary>
    /// <param name="document">The level.</param>
    /// <param name="path">The script. It needs an event for <see cref="ScriptSignal.Held" />.</param>
    /// <param name="settings">Those that are not left at their defaults.</param>
    /// <param name="signal">Where the brush is, and how.</param>
    /// <exception cref="LevelEditException">It has errors.</exception>
    void Hold(LevelDocument document, string path, PropertyMap settings, ScriptSignal signal);
}

/// <summary>A setting of a script, as it is on an object.</summary>
/// <param name="Object">In a copy of a prefab: the name of the object in it, such as <c>leaf</c>. Empty for the object itself.</param>
/// <param name="Number">The place of the script in the list of that object, from 0.</param>
/// <param name="Script">The file.</param>
/// <param name="Variable">What it is, and what it is when nobody sets it.</param>
/// <param name="Value">What it is now, as JSON. Null for the default.</param>
/// <param name="IsOwn">Whether it was set here, and not in the prefab or in the script.</param>
public sealed record ActorSetting(string Object, int Number, string Script, ScriptVariable Variable, string? Value, bool IsOwn);

/// <summary>A script on an object that listens to the keyboard. Who takes the object over, or anything of its machine, drives it.</summary>
/// <param name="Object">The object of the level that it is on, or the copy that this is in.</param>
/// <param name="Name">The name of that.</param>
/// <param name="Script">The file.</param>
/// <param name="Keys">Which keys, with the settings that it has there.</param>
public sealed record KeyListener(StableId Object, string Name, string Script, ImmutableArray<Key> Keys);

/// <summary>A value that belongs to a level, and who has to do with it.</summary>
/// <param name="Value">What it is.</param>
/// <param name="IsInLevel">Whether the level has it. Otherwise only scripts bring it.</param>
/// <param name="Now">What it is now, as JSON, or at rest what it starts with. For one that cells have, null.</param>
/// <param name="Cells">For one that cells have: in how many of them it is something else than nothing.</param>
/// <param name="Users">In the order in which they run, which is the order in which settings count.</param>
/// <param name="Problems">What does not fit together, for example two scripts that mean different things by the name.</param>
public sealed record SharedValueReport(SharedValue Value, bool IsInLevel, string? Now, int Cells, IReadOnlyList<SharedValueUser> Users, IReadOnlyList<ScriptProblem> Problems);

/// <summary>A script that has to do with a shared value.</summary>
/// <param name="Script">The file.</param>
/// <param name="Object">The object of the level that it is on, or the copy that this is in. For a material the surface that is made of it.</param>
/// <param name="Name">The name of that.</param>
/// <param name="Reads">Whether it reads it.</param>
/// <param name="Sets">Whether it sets it. The last one that does counts.</param>
/// <param name="Adds">Whether it adds to it.</param>
public sealed record SharedValueUser(string Script, StableId Object, string Name, bool Reads, bool Sets, bool Adds);

/// <param name="Actors">In the order in which they run.</param>
public sealed record ActorReport(IReadOnlyList<ActorStatus> Actors);

/// <summary>One script on one object.</summary>
/// <param name="Object">The object of the level, or the copy that it is in.</param>
/// <param name="Name">The name of the object, in a copy with that of the copy in front: <c>door-1/leaf</c>.</param>
/// <param name="Script">The file.</param>
/// <param name="Settings">What it was set to, by the object and by the copy.</param>
/// <param name="Problems">Why it does not run, or what to know about it.</param>
/// <param name="Variables">What they are now. Empty while the level is stopped.</param>
public sealed record ActorStatus(StableId Object, string Name, string Script, PropertyMap Settings, IReadOnlyList<ScriptProblem> Problems, IReadOnlyList<VariableStatus> Variables);
