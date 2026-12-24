//
// ChatWorld.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Chat;

/// <summary>
///     The players, their agents and the messages, as entities in a world of their own. Nothing of it is in a level. It belongs
///     to the <see cref="LevelWorkspace" />, so it stays when a module of the chat is replaced.
/// </summary>
/// <remarks>
///     <para>
///         <b>Threads.</b> The components change on the main thread only, although answers come from other threads:
///         <see cref="IChats" /> brings them there. A console program has no main thread; there a command runs on the thread
///         that asked. So whoever reads or changes something here holds <see cref="Gate" /> meanwhile. With a window it is
///         always free.
///     </para>
///     <para>Read as you like, but change chats through <see cref="IChats" />, which also saves them.</para>
/// </remarks>
public sealed class ChatWorld
{
    /// <summary>The reason in <see cref="Failed" /> of an answer that the person stopped. That is no problem to point out.</summary>
    public const string Stopped = "Stopped.";

    /// <summary>How the answer of a command starts that failed.</summary>
    public const string FailedPrefix = "Failed: ";

    /// <summary>In characters. The agent gets all of an answer, but a described level would make every chat file huge.</summary>
    public const int LongestKeptAnswer = 2000;

    private readonly Dictionary<StableId, List<StableId>> _children = [];
    private bool _isSorted;

    public ChatWorld()
    {
        Registry.ChangeEmitted += (in change) =>
        {
            Version++;
            _isSorted &= change.TypeName != ChildOfName;
        };
    }

    private static string ChildOfName => "chat.child-of";

    public Registry Registry
    {
        get;
    } = new();

    /// <summary>Hold it for a moment only, and never while waiting for the main thread.</summary>
    public Lock Gate
    {
        get;
    } = new();

    /// <summary>Goes up when anything here changed. For whoever draws it.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>The project whose chats these are, or null before the first look. Written by <see cref="IChats" />.</summary>
    public string? Project
    {
        get;
        set;
    }

    /// <summary>The chat that the person has chosen to see, or <see cref="StableId.None" /> for the newest. Whoever opens the chat panel for a chat writes it here.</summary>
    public StableId Chosen
    {
        get;
        set;
    }

    /// <summary>What the person has written and not sent yet.</summary>
    public string Draft
    {
        get;
        set;
    } = "";

    /// <summary>Why the newest messages are not in a file, or null when they are.</summary>
    public string? NotSaved
    {
        get;
        set
        {
            Version += field == value ? 0 : 1;
            field = value;
        }
    }

    /// <summary>Every chat of the project, by player and then by title.</summary>
    public IReadOnlyList<StableId> Agents()
    {
        var agents = new List<StableId>();
        foreach (var row in Registry.View<Agent>())
        {
            agents.Add(Registry.GetStableId(row.Entity));
        }

        return [.. agents.OrderBy(id => PlayerOf(id), StringComparer.Ordinal).ThenBy(id => Get<Agent>(id)?.Title, StringComparer.Ordinal).ThenBy(id => id)];
    }

    /// <summary>What belongs to an entity, in order: the messages of an agent, or what was done for a message.</summary>
    public IReadOnlyList<StableId> ChildrenOf(StableId parent)
    {
        if (!_isSorted)
        {
            _children.Clear();
            var all = new List<(StableId Id, ChildOf Place)>();
            foreach (var row in Registry.View<ChildOf>())
            {
                all.Add((Registry.GetStableId(row.Entity), row.Item1));
            }

            foreach (var family in all.GroupBy(child => child.Place.Parent))
            {
                _children[family.Key] = [.. family.OrderBy(child => child.Place.Index).ThenBy(child => child.Id).Select(child => child.Id)];
            }

            _isSorted = true;
        }

        return _children.TryGetValue(parent, out var children) ? children : [];
    }

    /// <summary>A component, or null when the entity does not have it or is not there.</summary>
    public T? Get<T>(StableId id) where T : struct
    {
        return Registry.TryGetEntity(id, out var entity) && Registry.TryGet<T>(entity, out var value) ? value : null;
    }

    public bool Has<T>(StableId id) where T : struct
    {
        return Registry.TryGetEntity(id, out var entity) && Registry.Has<T>(entity);
    }

    /// <summary>The name of the player an agent belongs to.</summary>
    public string? PlayerOf(StableId agent)
    {
        return Get<ChildOf>(agent) is { } place ? Get<Player>(place.Parent)?.Name : null;
    }

    /// <summary>The answer an agent is writing now, or <see cref="StableId.None" />.</summary>
    public StableId AnswerOf(StableId agent)
    {
        return ChildrenOf(agent) is [.., var last] && Has<Answering>(last) ? last : StableId.None;
    }

    /// <summary>What a chat has cost so far, in dollars.</summary>
    public decimal CostOf(StableId agent)
    {
        return ChildrenOf(agent).Sum(message => Get<Cost>(message)?.Dollars ?? 0);
    }
}
