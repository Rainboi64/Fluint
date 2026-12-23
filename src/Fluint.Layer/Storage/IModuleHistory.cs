//
// IModuleHistory.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Storage;

/// <summary>
///     The durable record of hot swapping: which versions of each module were built, which of them are in use,
///     which set last worked, and a log of everything that was done.
/// </summary>
/// <remarks>
///     Every version belongs to a <i>source folder</i> (the one given to <c>--hotswap</c>), because that is where
///     the built files are. Two folders can hold different modules with the same name.
/// </remarks>
public interface IModuleHistory
{
    /// <summary>Records a new build and returns its number: 1 for the first build of a module, then 2, 3 ...</summary>
    int AddVersion(string sourceFolder, string module, string sha256);

    /// <summary>Every recorded build of a module, oldest first.</summary>
    IReadOnlyList<ModuleVersionRecord> GetVersions(string sourceFolder, string module);

    /// <summary>Stores the outcome of trying a version in a separate process.</summary>
    void SetTested(string sourceFolder, string module, int version, bool passed);

    /// <summary>
    ///     Called once when the program starts. Returns the versions to load instead of the DLLs that came with
    ///     Fluint.
    /// </summary>
    /// <remarks>
    ///     The set in use only becomes the <i>last known good</i> set when the program ends normally
    ///     (<see cref="EndSession" />). If the previous session never got there and had changed the set, that
    ///     change may be what crashed it, so this goes back to the last known good set and says so in
    ///     <see cref="ModuleSession.Recovered" />.
    /// </remarks>
    ModuleSession BeginSession(string sourceFolder);

    /// <summary>Records that a version is in use from now on. 0 means the DLL that came with Fluint.</summary>
    void SetActive(string sourceFolder, string module, int version);

    /// <summary>The program is ending normally: the set in use becomes the last known good one.</summary>
    void EndSession(string sourceFolder);

    /// <summary>
    ///     Adds a line to the log, with the caller of the command that is running
    ///     (<see cref="Commands.CommandContext.Current" />) as the one who did it. The oldest lines are dropped when
    ///     the log gets long.
    /// </summary>
    void Log(string action, string module, int? version, bool succeeded, string? detail);

    /// <summary>The newest <paramref name="count" /> log lines, newest first.</summary>
    IReadOnlyList<ModuleLogEntry> GetLog(int count);
}

/// <summary>One build of a module.</summary>
/// <param name="Sha256">Fingerprint of the built files. A file that no longer matches is not loaded.</param>
/// <param name="Tested">Whether its checks passed in a separate process. Null when it was never tried.</param>
public sealed record ModuleVersionRecord(int Version, string Sha256, DateTimeOffset BuiltAt, bool? Tested);

/// <summary>What <see cref="IModuleHistory.BeginSession" /> decided.</summary>
/// <param name="Active">Module name to version number.</param>
/// <param name="Recovered">True when the last session ended abnormally after a swap and its changes were undone.</param>
public sealed record ModuleSession(IReadOnlyDictionary<string, int> Active, bool Recovered);

/// <summary>One line of the swap log.</summary>
/// <param name="Caller">Who asked for it. Null when Fluint did it by itself, at the start for example.</param>
public sealed record ModuleLogEntry(
    DateTimeOffset At,
    string Action,
    string Module,
    int? Version,
    bool Succeeded,
    string? Detail,
    string? Caller);
