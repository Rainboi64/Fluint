//
// IApplicationStorage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.Storage;

/// <summary>
///     The application database: everything the program itself writes and a person never edits by hand.
///     There is one per install. Hand-edited settings (theme, key bindings, window options) are NOT here;
///     they stay as JSON files behind <see cref="Configuration.IConfigurationManager" />.
/// </summary>
/// <remarks>
///     This is only the contract. The implementation lives in <c>Fluint.Storage</c>, which the executables
///     reference directly: the host opens the database before any module is loaded and hands this instance to
///     the container. It is marked <see cref="IModule" /> only so the container can hand it out like any other
///     service; it is never discovered by scanning the <c>base</c> folder.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IApplicationStorage : IModule
{
    /// <summary>
    ///     Small named values such as window layout or recent files.
    /// </summary>
    IStateStore State
    {
        get;
    }

    /// <summary>
    ///     Commands typed into the console, newest kept, oldest dropped.
    /// </summary>
    IConsoleHistory ConsoleHistory
    {
        get;
    }

    /// <summary>
    ///     The user's choices about which modules load.
    /// </summary>
    IModuleOverrides ModuleOverrides
    {
        get;
    }
}
