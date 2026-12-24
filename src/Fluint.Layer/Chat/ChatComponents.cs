//
// ChatComponents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Chat;

// The components in the ChatWorld. A player has agents, an agent has messages, and a message has what was done for it:
//
//     Player
//       Agent, Model, StopRequested                    one chat
//         Message, Author, Attached                    a question
//         Message, Author, Cost, Failed, Answering     an answer
//           ToolCall
//           LevelChange

/// <summary>What the entity belongs to, and its place among the others there.</summary>
[Component("chat.child-of")]
public readonly record struct ChildOf(StableId Parent, int Index);

/// <summary>A person. Their agents can do what they can do, and never more.</summary>
[Component("chat.player")]
public readonly record struct Player(string Name);

/// <summary>One chat with an AI.</summary>
/// <param name="Name">The <see cref="IChatAgent.Name" /> of the module that answers.</param>
/// <param name="Title">What the chat is called: the beginning of the first message.</param>
[Component("chat.agent")]
public readonly record struct Agent(string Name, string Title);

[Component("chat.model")]
public readonly record struct Model(string Name);

/// <summary>On an agent: whoever sets this stops its answer. It is gone when the agent has stopped.</summary>
[Component("chat.stop-requested")]
public readonly record struct StopRequested;

[Component("chat.message")]
public readonly record struct Message(string Text);

/// <param name="Name">The name of the person or of the agent.</param>
/// <param name="IsAgent">Which of the two.</param>
[Component("chat.author")]
public readonly record struct Author(string Name, bool IsAgent);

/// <summary>The objects of the level that were selected when the message was sent.</summary>
[Component("chat.attached")]
public readonly record struct Attached(ImmutableArray<StableId> Objects)
{
    public bool Equals(Attached other)
    {
        return Objects.AsSpan().SequenceEqual(other.Objects.AsSpan());
    }

    public override int GetHashCode()
    {
        return Objects.IsDefault ? 0 : Objects.Length;
    }
}

/// <summary>On an answer that is still being written.</summary>
[Component("chat.answering")]
public readonly record struct Answering;

[Component("chat.cost")]
public readonly record struct Cost(decimal Dollars);

/// <summary>Why there is no answer, or only a part of one. On an agent: why its file cannot be used.</summary>
[Component("chat.failed")]
public readonly record struct Failed(string Reason);

public enum ToolCallState
{
    Running,
    Done,
    Failed
}

/// <summary>A command that the agent ran.</summary>
/// <param name="Command">For example <c>level-edit</c>.</param>
/// <param name="Input">The arguments as JSON.</param>
/// <param name="Answer">What it answered, cut after <see cref="ChatWorld.LongestKeptAnswer" /> characters.</param>
/// <param name="State">How it went.</param>
[Component("chat.tool-call")]
public readonly record struct ToolCall(string Command, string Input, string Answer, ToolCallState State);

/// <summary>Something the agent changed in a level: one undo step.</summary>
/// <param name="Step">
///     The step, to take exactly this back. Null when Fluint was closed since: the history of a level is not saved.
/// </param>
/// <param name="Label">What was done, for example <c>create_box</c>.</param>
/// <param name="Level">The file of the level, or null when it had none.</param>
/// <param name="Objects">What was changed, to show it.</param>
/// <param name="IsUndone">Whether it was taken back.</param>
[Component("chat.level-change")]
public readonly record struct LevelChange(LevelUndoStep? Step, string Label, string? Level, ImmutableArray<StableId> Objects, bool IsUndone = false)
{
    public bool Equals(LevelChange other)
    {
        return ReferenceEquals(Step, other.Step) && Label == other.Label && Level == other.Level && IsUndone == other.IsUndone
               && Objects.AsSpan().SequenceEqual(other.Objects.AsSpan());
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Label, Level, IsUndone);
    }
}

/// <summary>On an agent: the file its chat is in, as it was when it was last read or written here.</summary>
[Component("chat.file")]
public readonly record struct ChatFile(string Path, long Size, DateTime Changed);
