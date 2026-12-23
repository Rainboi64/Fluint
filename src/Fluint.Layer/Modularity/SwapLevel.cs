//
// SwapLevel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.Modularity;

/// <summary>How much of the program has to stop before a module can be replaced by another version.</summary>
public enum SwapLevel
{
    /// <summary>
    ///     The whole program. Used for everything the running process is built on (<c>Fluint.Layer</c>, the
    ///     executables, what they reference), for modules that share code with one another, and for every
    ///     module that does not say otherwise.
    /// </summary>
    RestartRequired = 0,

    /// <summary>
    ///     The part of the program that runs on it, for example the window or the graphics backend. Nothing can
    ///     restart a subsystem by itself yet, so today such a module is refused like
    ///     <see cref="RestartRequired" />; the level records what would be enough.
    /// </summary>
    SubsystemRestart = 1,

    /// <summary>
    ///     Nothing. The module lives in its own collectible load context and can be swapped while the program
    ///     runs.
    /// </summary>
    Live = 2
}
