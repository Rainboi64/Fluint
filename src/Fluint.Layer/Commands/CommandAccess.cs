//
// CommandAccess.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.Commands;

/// <summary>
///     How much a command can do. Every command declares one, and callers that are not the person at the
///     keyboard (an AI agent, a script from somewhere else) are only offered the levels they were granted.
///     This is the "principle of least privilege": give a caller the smallest set of abilities that still
///     lets it do its job, so a mistake or a hostile instruction can do little harm.
/// </summary>
/// <remarks>
///     The values are ordered: a higher number can do more damage. A command that declares nothing is
///     <see cref="Dangerous" />, because a wrong guess in that direction only costs convenience.
/// </remarks>
public enum CommandAccess
{
    /// <summary>
    ///     Only looks. Running it any number of times leaves the editor, the scene and the disk as they were.
    /// </summary>
    Read = 0,

    /// <summary>
    ///     Changes the editor or the scene (a colour, the camera, the selection), and nothing outside them.
    /// </summary>
    Write = 1,

    /// <summary>
    ///     Anything that reaches beyond the editor's own state: ends the process, reads or writes files the
    ///     caller names, opens network connections, blocks for a long time, or runs other commands (which
    ///     would let a caller reach a command it was not offered).
    /// </summary>
    Dangerous = 2
}
