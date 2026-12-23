//
// InitializationMethod.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

namespace Fluint.Layer;

/// <summary>
///     The lifetime of a module: how many objects the module loader creates for one module interface,
///     and how long each of them lives.
/// </summary>
/// <remarks>
///     Put it on the module <b>interface</b> with <see cref="InitializationAttribute" />. Every class that
///     implements the interface gets that lifetime.
/// </remarks>
public enum InitializationMethod
{
    /// <summary>
    ///     A new object on every request. Two callers never share one, and the loader does not keep it:
    ///     whoever asked for it owns it (and disposes it, if it is disposable).
    /// </summary>
    Transient = 0,

    /// <summary>
    ///     The old name of <see cref="Transient" />. It has the same value, so interfaces and manifests that
    ///     say <c>Scoped</c> keep working.
    /// </summary>
    /// <remarks>
    ///     The name is misleading. In dependency injection, "scoped" means one object per scope (for example
    ///     one per window), shared by everything inside that scope. The loader has no scopes yet, so use
    ///     <see cref="Transient" /> in new code.
    /// </remarks>
    Scoped = Transient,

    /// <summary>
    ///     One object per <see cref="DependencyInjection.ModulePacket" />, created the first time something asks
    ///     for it and shared by every caller after that. The packet owns it and disposes it when the runtime is
    ///     killed.
    /// </summary>
    Singleton = 1,

    /// <summary>
    ///     Every class that implements the interface is created once, and all of them are handed out together
    ///     as a list (<see cref="DependencyInjection.ModulePacket.GetInstances()" />). Used for plug-in style
    ///     modules such as jobs, console commands and tools. The packet owns them, like singletons.
    /// </summary>
    Instanced = 2
}
