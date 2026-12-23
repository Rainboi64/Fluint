//
// IMultiplayer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Threading.Tasks;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Multiplayer;

/// <summary>
///     Shares an open level with other people. One of them hosts it from their own Fluint and the others join.
/// </summary>
/// <remarks>
///     <para>
///         This only opens and closes the connection and decides who may do what. Editing goes through
///         <see cref="ILevelEditor" /> as always, and who is here, what they look at and what they hold is in
///         <see cref="LevelDocument.Sharing" />, with a version number to compare per frame.
///     </para>
///     <para>
///         <b>Persons only.</b> <see cref="Host" />, <see cref="Allow" />, <see cref="AllowCopies" />,
///         <see cref="Remove" /> and <see cref="Invitation" /> refuse when an agent's command is running or an agent
///         moves the mouse with scripted input: nobody can open the level or raise rights but the person.
///     </para>
///     <para>One level at a time. Call it from the main thread. Replacing the module ends the connection with a message.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IMultiplayer : IModule
{
    /// <summary>The level that is shared now, or null.</summary>
    LevelDocument? Document
    {
        get;
    }

    /// <summary>
    ///     What to give to somebody who should join. It contains the secret code, so do not show it in an answer to
    ///     an agent. Null when this program does not host.
    /// </summary>
    string? Invitation
    {
        get;
    }

    /// <summary>Lets others join a level that is open here. Everybody who joins may only look at first.</summary>
    /// <param name="document">Which level.</param>
    /// <param name="name">What the others see as your name.</param>
    /// <param name="port">Where to listen, or 0 for any free port.</param>
    /// <returns>The invitation.</returns>
    /// <exception cref="LevelEditException">It cannot be done, or it was not the person who asked.</exception>
    string Host(LevelDocument document, string name, int port = 0);

    /// <summary>
    ///     Joins a level and opens it as the current one. The task is done when the level is here. Do not wait for it
    ///     on the main thread, which has to put the level together.
    /// </summary>
    /// <exception cref="LevelEditException">The code is wrong, or nobody answers.</exception>
    Task<LevelDocument> JoinAsync(string invitation, string name);

    /// <summary>Stops hosting, or leaves. A guest's level is closed, unless the host allows copies.</summary>
    void Leave();

    /// <summary>Decides what a guest, or a guest's agents, may do. Can be changed at any time.</summary>
    /// <param name="person">The <see cref="LevelPerson.Number" />.</param>
    /// <param name="access">What they may do from now on.</param>
    /// <param name="agents">True for the switch of their agents, false for the person.</param>
    void Allow(int person, LevelAccess access, bool agents = false);

    /// <summary>Whether guests may save a copy.</summary>
    void AllowCopies(bool allowed);

    /// <summary>Ends a guest's connection. The invitation changes, so that they cannot use the old one again.</summary>
    /// <returns>The new invitation.</returns>
    string Remove(int person);
}
