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
///     reference directly: the host opens the database before any module is loaded and registers the open
///     instance with <c>ModuleCollection.AddInstance</c>. It is a host service, not a module: it is never
///     discovered by scanning the <c>base</c> folder, so it does not derive from <see cref="IModule" />.
///     A module receives it as a constructor parameter or through <c>ModulePacket.Resolve</c>.
/// </remarks>
public interface IApplicationStorage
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

    /// <summary>
    ///     Which versions of hot-swapped modules exist, which are in use, and what was done with them.
    /// </summary>
    IModuleHistory ModuleHistory
    {
        get;
    }

    /// <summary>
    ///     Queued jobs that outlive the program. For the job queue only; see <see cref="Work.IWorkQueue" />.
    /// </summary>
    IWorkStore Work
    {
        get;
    }

    /// <summary>
    ///     Queued jobs that are gone when the program ends. They are held here and not by the queue, so that they
    ///     are still there after the queue's module was replaced at run time.
    /// </summary>
    IWorkStore TemporaryWork
    {
        get;
    }
}
