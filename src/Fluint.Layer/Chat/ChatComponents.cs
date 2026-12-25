//
// ChatComponents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Chat;

// The components in the ChatWorld. A player has agents, an agent has messages, and a message has what was done for it:
//
//     Player
//       Agent, Model, StopRequested                    one chat
//         Message, Author, Attached, LookingAt         a question
//         Message, Author, Cost, Failed, Answering     an answer
//           ToolCall, Writing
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

/// <summary>What the person was looking at when the message was sent, so that "here" and "that side" mean something.</summary>
/// <param name="Level">The file of the level, or an empty text when it had none.</param>
/// <param name="View">The direction of the view that the mouse was in last.</param>
/// <param name="Position">Where the camera was. In a flat view the same as <paramref name="Target" />.</param>
/// <param name="Target">The point in the middle of the view.</param>
[Component("chat.looking-at")]
public readonly record struct LookingAt(string Level, LevelView View, Vector3 Position, Vector3 Target)
{
    /// <summary>What the person at the screen looks at now, or null when no map editor is open.</summary>
    public static LookingAt? Now(LevelWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (!workspace.Map.IsOpen || workspace.Current is not { } level)
        {
            return null;
        }

        var id = workspace.Map.ActiveView;
        var direction = workspace.Map.DirectionOf(id);
        var size = workspace.Map.Panes.TryGetValue(id, out var pane) ? pane.Size : new Vector2(800, 600);
        var camera = MapView.Of(workspace.Map.SessionIn(level), id, direction, size).Camera;
        return new LookingAt(level.Path ?? "", direction, camera.Position, camera.Target);
    }

    /// <summary>In a sentence, for the agent.</summary>
    public override string ToString()
    {
        var where = Level.Length == 0 ? "a new level" : Level;
        return View == LevelView.Perspective
            ? $"Looking at {where} in the 3D view, from {Write(Position)} towards {Write(Target)}"
            : $"Looking at {where} in the {LevelViews.NameOf(View)} view, around {Write(Target)}";
    }

    private static string Write(Vector3 point)
    {
        return string.Create(CultureInfo.InvariantCulture, $"({point.X:0.##}, {point.Y:0.##}, {point.Z:0.##})");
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

/// <summary>On a call that the agent is still writing. It has not run yet, and it is not saved.</summary>
/// <param name="Label">What the agent calls it, when that is written already and the command has such a parameter. Otherwise empty.</param>
/// <param name="Count">How many things its list has so far: operations, objects or whatever the command takes. 0 when it takes no list.</param>
[Component("chat.writing")]
public readonly record struct Writing(string Label, int Count);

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
