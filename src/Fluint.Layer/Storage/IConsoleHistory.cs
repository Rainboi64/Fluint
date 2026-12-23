//
// IConsoleHistory.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;

namespace Fluint.Layer.Storage;

/// <summary>
///     The commands typed into the console. Append-only: a command is added once and never edited.
///     The history is bounded: once it holds <see cref="Capacity" /> commands, adding one drops the oldest.
/// </summary>
public interface IConsoleHistory
{
    /// <summary>
    ///     The largest number of commands kept.
    /// </summary>
    int Capacity
    {
        get;
    }

    /// <summary>
    ///     Adds a command as the newest entry. Blank commands are ignored.
    /// </summary>
    void Append(string command);

    /// <summary>
    ///     The newest <paramref name="count" /> commands, ordered oldest first, so the last element is the
    ///     command typed most recently (the order an "arrow up" history list expects).
    /// </summary>
    IReadOnlyList<string> Last(int count);

    /// <summary>
    ///     How many commands are stored right now.
    /// </summary>
    int Count();

    /// <summary>
    ///     Deletes every stored command.
    /// </summary>
    void Clear();
}
