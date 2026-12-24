//
// IAnswer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Chat;

/// <summary>One answer while it is written: what an <see cref="IChatAgent" /> gets to read, and all it can do.</summary>
/// <remarks>Any thread may use it. When the answer is over, <see cref="Write" /> and <see cref="Spent" /> do nothing any more.</remarks>
public interface IAnswer
{
    /// <summary>In whose name <see cref="Run" /> works. The same for all answers of a chat, so that they share one undo list.</summary>
    CommandCaller Caller
    {
        get;
    }

    string Question
    {
        get;
    }

    /// <summary>The objects of the level that were selected and sent along.</summary>
    IReadOnlyList<StableId> Attached
    {
        get;
    }

    /// <summary>What the person was looking at, or null when that is not known.</summary>
    LookingAt? LookingAt => null;

    /// <summary>The earlier messages of this chat, oldest first.</summary>
    IReadOnlyList<ChatTurn> Before
    {
        get;
    }

    /// <summary>One of <see cref="IChatAgent.Models" />, or whatever else the person typed. Empty when there is nothing to choose.</summary>
    string Model
    {
        get;
    }

    /// <summary>What <see cref="Run" /> accepts now, with the JSON Schema of every input. It can change during an answer.</summary>
    IReadOnlyList<GatewayCommand> Commands
    {
        get;
    }

    /// <summary>Adds text to the answer. It is on the screen with the next frame.</summary>
    void Write(string text);

    /// <summary>
    ///     Says that a call is being written, so that the person sees what it is about before it is complete. Whoever knows the command shows
    ///     what it would do. It is only news: <see cref="Run" /> or <see cref="Include" /> takes the place of it when the call comes.
    /// </summary>
    /// <param name="command">Its name, for example <c>level-edit</c>.</param>
    /// <returns>Takes the arguments as they are written. Dispose it when it is known that the call will not come; otherwise the end of the answer does that.</returns>
    ICallDraft Draft(string command);

    /// <summary>
    ///     Runs a command, one at a time. This is the only way to see or change the level, with the same rights as an agent
    ///     that is connected over MCP.
    /// </summary>
    /// <param name="command">Its name, for example <c>level-edit</c>.</param>
    /// <param name="input">The arguments as a JSON object. Empty text means none.</param>
    /// <returns>The result as text for the AI. When the command failed, it starts with <see cref="ChatWorld.FailedPrefix" /> and says why.</returns>
    /// <exception cref="OperationCanceledException">The answer was stopped.</exception>
    Task<string> Run(string command, string input);

    /// <summary>
    ///     Runs a command that somebody else asked for as a part of this answer: it is noted and can be taken back like those of
    ///     <see cref="Run" />. For an agent that uses Fluint by itself, over MCP. One at a time; it blocks until the command is done.
    /// </summary>
    /// <param name="caller">Who asked, and in whose name the command changes the level.</param>
    /// <param name="command">What they asked for.</param>
    /// <param name="input">The arguments as JSON.</param>
    /// <param name="run">Runs it, with their rights. Not called when the answer was stopped before.</param>
    /// <exception cref="OperationCanceledException">The answer was stopped.</exception>
    CommandResult Include(CommandCaller caller, CommandDescriptor command, string input, Func<CommandResult> run);

    /// <summary>Adds to what this answer cost. Call it as soon as something is known to be paid, also before the end.</summary>
    void Spent(decimal dollars);
}

/// <summary>A call that an agent is writing. Any thread may use it.</summary>
public interface ICallDraft : IDisposable
{
    /// <summary>Adds what comes next of the arguments, as JSON and wherever it was cut. Does nothing any more once the call has come.</summary>
    void Write(string more);
}

/// <summary>An earlier message.</summary>
/// <param name="Author">Who wrote it.</param>
/// <param name="Text">Empty when an agent only ran commands, or failed at once.</param>
/// <param name="Attached">The objects that were sent along.</param>
/// <param name="Calls">The commands the agent ran for it. Long answers of commands are cut.</param>
/// <param name="LookingAt">What the person was looking at, or null.</param>
public sealed record ChatTurn(Author Author, string Text, ImmutableArray<StableId> Attached, ImmutableArray<ToolCall> Calls, LookingAt? LookingAt = null);

/// <summary>An agent cannot answer, for a reason the person can do something about. The message is shown to them as it is.</summary>
/// <remarks>Never put a key or anything else that is secret in it: it is saved with the chat.</remarks>
public sealed class ChatException(string message) : Exception(message);
