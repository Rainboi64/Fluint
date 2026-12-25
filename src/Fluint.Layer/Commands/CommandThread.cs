//
// CommandThread.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Commands;

/// <summary>
///     Which thread a command's <see cref="ICommand.Run" /> executes on.
/// </summary>
public enum CommandThread
{
    /// <summary>
    ///     The main thread, between two frames. The default: the command may read and change editor state
    ///     (geometry, windows, UI, OpenGL) without locks, because nothing else touches that state meanwhile.
    ///     It must return quickly, since the window is frozen until it does. One that takes longer than half a second is named in the log.
    /// </summary>
    Main,

    /// <summary>
    ///     The thread that issued the command (the console's, or a script's). For commands that wait: sleeping,
    ///     network or file IO, running other commands. Such a command must not touch editor state directly; it
    ///     hands that part to <see cref="Fluint.Layer.Threading.IMainThreadDispatcher" />.
    /// </summary>
    Caller
}

/// <summary>
///     Overrides the thread a command runs on. Without it a command runs on <see cref="CommandThread.Main" />.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class CommandThreadAttribute : Attribute
{
    public CommandThreadAttribute(CommandThread thread)
    {
        Thread = thread;
    }

    public CommandThread Thread
    {
        get;
    }
}
