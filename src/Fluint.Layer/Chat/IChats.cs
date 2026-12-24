//
// IChats.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Chat;

/// <summary>Runs the chats with AI agents: starts and stops answers, takes back what they did, and keeps everything in files.</summary>
/// <remarks>
///     <para>
///         This only does things. What there is to see is in <see cref="LevelWorkspace.Chats" />: compare
///         <see cref="ChatWorld.Version" /> per frame.
///     </para>
///     <para>
///         <b>Persons only.</b> Everything that changes a chat refuses while an agent's command is running or an agent moves the
///         mouse with scripted input. So an agent cannot start another one, and cannot make itself answer in a circle.
///     </para>
///     <para>
///         <b>Files.</b> Every chat is a text file in <c>chats/</c> of the project. An answer is saved about twice a second while
///         it is written, so a crash loses no more than that.
///     </para>
///     <para>Call it from the main thread, where there is one.</para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IChats : IModule
{
    /// <summary>The names of the agents that can be chosen now.</summary>
    IReadOnlyList<string> Agents
    {
        get;
    }

    /// <summary>The models an agent offers. Empty when there is no such agent.</summary>
    IReadOnlyList<string> ModelsOf(string agent);

    /// <summary>The key an agent needs from the person, or null.</summary>
    ChatKey? KeyOf(string agent);

    /// <summary>Whether an agent that is not always there could answer now. Null when that is no question.</summary>
    ChatAgentState? StateOf(string agent);

    /// <summary>
    ///     Who answers when the person has not just chosen somebody: the wanted agent, or the first there is. When that one has no
    ///     key yet and another one waits for a message without needing one, it is the one that waits.
    /// </summary>
    /// <returns>An empty text when there is no agent.</returns>
    string AgentFor(string? wanted);

    /// <summary>
    ///     Brings <see cref="LevelWorkspace.Chats" /> up to date with the files. Cheap when nothing changed: call it before
    ///     every look.
    /// </summary>
    void Refresh();

    /// <summary>Begins an empty chat of the person at this computer. It gets a file with the first message.</summary>
    /// <param name="agent">Who answers. Left out: whoever answered in the newest chat, or else the first there is.</param>
    /// <param name="model">Left out: the agent's usual one.</param>
    /// <exception cref="LevelEditException">There is no such agent.</exception>
    StableId Start(string? agent = null, string? model = null);

    /// <summary>Changes who answers from the next message on.</summary>
    /// <exception cref="LevelEditException">There is no such agent, or it is somebody else's chat.</exception>
    void Choose(StableId chat, string agent, string? model = null);

    /// <summary>Sends a message and lets the agent answer it.</summary>
    /// <param name="chat">A chat of this person, whose agent is not answering already.</param>
    /// <param name="text">The message.</param>
    /// <param name="attached">Objects of the current level that it is about.</param>
    /// <returns>The answer, which is empty at first.</returns>
    /// <exception cref="LevelEditException">It cannot be sent.</exception>
    StableId Send(StableId chat, string text, params IReadOnlyList<StableId> attached);

    /// <summary>Stops the answer an agent is writing. Nothing happens when it is not.</summary>
    void Stop(StableId chat);

    /// <summary>
    ///     Takes back what an answer changed in levels, and nothing else: what somebody has changed since stays as it is.
    /// </summary>
    /// <param name="id">An answer, or one <see cref="LevelChange" /> of it.</param>
    /// <returns>A sentence for everything that was left alone.</returns>
    /// <exception cref="LevelEditException">There is nothing to take back, or it is not possible any more.</exception>
    IReadOnlyList<string> Undo(StableId id);
}
