//
// ICommandRegistry.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Commands;

/// <summary>
///     The one place that knows which commands exist. The console, the runner, <c>help</c>, <c>list</c>,
///     tab completion and the gateway all ask here, so they can never disagree about what is available.
/// </summary>
/// <remarks>
///     <para>
///         <b>Nothing is cached.</b> Every question is answered by looking at the modules that are loaded at
///         that moment. When modules are added or removed while the program runs, the next question already
///         sees the new set; there is no copy that could be out of date.
///     </para>
///     <para>
///         <b>Telling others.</b> Looking things up fresh does not tell anyone that something changed. Code
///         that adds or removes command modules calls <see cref="Refresh" /> afterwards, and whoever shows a
///         list to someone else (the MCP server tells connected agents that the tool list changed) listens to
///         <see cref="Changed" />.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ICommandRegistry : IModule
{
    /// <summary>
    ///     Every command that is loaded right now and declared correctly, sorted by name. A new list on every
    ///     call.
    /// </summary>
    IReadOnlyList<CommandDescriptor> Commands
    {
        get;
    }

    /// <summary>
    ///     Raised by <see cref="Refresh" /> when a command was added, removed or described differently (its
    ///     parameters, for example) since the last time <see cref="Refresh" /> looked. It may be raised on any
    ///     thread.
    /// </summary>
    event Action Changed;

    /// <summary>
    ///     Finds a command by name. Case does not matter, and '-' and '_' are the same character.
    /// </summary>
    /// <returns>The command, or null when none has that name.</returns>
    ICommand Find(string name);

    /// <summary>
    ///     A module swap does this by itself. Call it after changing the commands in any other way: it looks at
    ///     the commands again and raises
    ///     <see cref="Changed" /> if the set differs from the last look. The first call always counts as a
    ///     change, because there is nothing to compare with yet.
    /// </summary>
    void Refresh();
}
