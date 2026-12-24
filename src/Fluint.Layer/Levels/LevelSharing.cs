//
// LevelSharing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>What somebody may do in a shared level.</summary>
public enum LevelAccess
{
    /// <summary>See everything, change nothing.</summary>
    Look,

    /// <summary>Change the level.</summary>
    Build
}

/// <summary>This program's part in a shared level.</summary>
public enum LevelSharingState
{
    /// <summary>This program has the level; it decides the order of all changes.</summary>
    Hosting,

    /// <summary>The level belongs to another program and this one follows it.</summary>
    Joined,

    /// <summary>It is over. A host goes on alone; what a guest still sees is only a picture of the last state.</summary>
    Ended
}

/// <summary>What somebody is looking at.</summary>
/// <param name="Selected">The selected objects, at most <see cref="MostSelected" />.</param>
/// <param name="View">The view they use (<c>top</c>, <c>perspective</c> …), or null when they have none.</param>
/// <param name="Camera">Their camera in that view.</param>
public sealed record LevelPresence(ImmutableArray<StableId> Selected, string? View, LevelCamera Camera)
{
    public const int MostSelected = 200;

    public static LevelPresence None
    {
        get;
    } = new([], null, default);

    /// <summary>Where they point, or null. For everybody but the people of this program it comes from outside.</summary>
    public LevelPointer? Pointer
    {
        get;
        init;
    }

    public bool Equals(LevelPresence? other)
    {
        return other is not null && View == other.View && Camera == other.Camera && Pointer == other.Pointer
               && Selected.AsSpan().SequenceEqual(other.Selected.AsSpan());
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(View, Camera, Selected.Length, Pointer);
    }
}

/// <summary>Somebody in a shared level, together with the agents that work for them.</summary>
public sealed record LevelPerson
{
    /// <summary>What the messages call them. The host is 1; a number is not used again while the level is shared.</summary>
    public required int Number
    {
        get;
        init;
    }

    /// <summary>Different for everybody in the level.</summary>
    public required string Name
    {
        get;
        init;
    }

    /// <summary>A colour to tell them apart, as <c>#rrggbb</c>.</summary>
    public required string Color
    {
        get;
        init;
    }

    public LevelAccess Access
    {
        get;
        init;
    }

    /// <summary>The switch for their agents. What counts is <see cref="AccessOf" />: never more than the person has.</summary>
    public LevelAccess AgentAccess
    {
        get;
        init;
    }

    public LevelPresence Presence
    {
        get;
        init;
    } = LevelPresence.None;

    public LevelPresence AgentPresence
    {
        get;
        init;
    } = LevelPresence.None;

    public bool IsHost => Number == LevelSharing.HostNumber;

    public LevelAccess AccessOf(bool isAgent)
    {
        return isAgent && AgentAccess < Access ? AgentAccess : Access;
    }

    public string NameOf(bool isAgent)
    {
        return isAgent ? $"{Name}'s agent" : Name;
    }
}

/// <summary>Somebody is dragging an object. Until they let go nobody else can change it.</summary>
/// <param name="Object">What they hold. A group stands for everything in it.</param>
/// <param name="Person">The <see cref="LevelPerson.Number" />.</param>
/// <param name="IsAgent">Whether it is one of the person's agents.</param>
/// <param name="Drag">The drag it belongs to; its number is unique together with the person.</param>
/// <param name="Session">Whose drag, when it happens in this program. Otherwise null.</param>
public sealed record LevelHold(StableId Object, int Person, bool IsAgent, long Drag, LevelSession? Session = null);

/// <summary>Something a user should know, for example that their change was refused.</summary>
/// <param name="Number">Goes up by one with every notice.</param>
/// <param name="Text">A sentence.</param>
/// <param name="Session">Whom it concerns, or null for everybody in this program.</param>
public sealed record LevelNotice(long Number, string Text, LevelSession? Session);

/// <summary>What an edit did to its user's history, so that a refusal can take that back too.</summary>
public sealed record LevelHistoryMove(List<LevelUndoStep> TakenFrom, LevelUndoStep? Taken, List<LevelUndoStep> AddedTo, LevelUndoStep? Added)
{
    public void TakeBack()
    {
        var index = AddedTo.FindLastIndex(step => ReferenceEquals(step, Added));
        if (index >= 0)
        {
            AddedTo.RemoveAt(index);
        }

        if (Taken != null)
        {
            TakenFrom.Add(Taken);
        }
    }
}

public enum LevelSharedEditKind
{
    Change,
    DragBegun,
    DragEnded
}

/// <summary>Something a user of this program did that the others have to hear about.</summary>
public sealed record LevelSharedEdit(LevelSharedEditKind Kind, LevelSession Session, string Label)
{
    /// <summary>The drag it is part of, or 0.</summary>
    public long Drag
    {
        get;
        init;
    }

    public IReadOnlyList<Change> Changes
    {
        get;
        init;
    } = [];

    /// <summary>With <see cref="LevelSharedEditKind.DragBegun" />: what is held.</summary>
    public ImmutableArray<StableId> Held
    {
        get;
        init;
    } = [];

    public LevelHistoryMove? History
    {
        get;
        init;
    }
}

/// <summary>
///     The shared side of an open level: who is here, what they may do, and who holds what. A document has one only
///     while it is shared (<see cref="LevelDocument.Sharing" />).
/// </summary>
/// <remarks>
///     <para>
///         <b>For whoever draws it.</b> Compare <see cref="Version" /> with the last one you saw, once per frame. There
///         are no events on purpose: a subscription would keep a module alive after it was replaced.
///     </para>
///     <para>
///         <b>Two writers.</b> <see cref="ILevelEditor" /> asks here whether an edit is allowed and leaves what it did in
///         <see cref="Outbox" />. The <see cref="Multiplayer.IMultiplayer" /> module empties that and fills in the
///         rest. Neither knows the other. Like the document this is plain data, used from one thread.
///     </para>
///     <para>
///         <b>Checked twice.</b> The questions here give the person an answer at once. The host asks them again for
///         every change that arrives, so a guest who changes their program gains nothing.
///     </para>
/// </remarks>
public sealed class LevelSharing
{
    public const int HostNumber = 1;

    // More than anybody needs at once; the rest of the message list is for looking back.
    private const int KeptNotices = 50;

    // Like the circle check in LevelDocument.AllMembersOf, but this runs for every edit.
    private const int DeepestGroup = 64;

    private readonly Dictionary<StableId, LevelHold> _holds = [];
    private readonly List<LevelNotice> _notices = [];
    private readonly Dictionary<(int Person, bool IsAgent), LevelWork> _works = [];
    private long _lastDrag;
    private long _lastNotice;

    public LevelSharing(LevelSharingState state, int me)
    {
        State = state;
        Me = me;
    }

    /// <summary>Goes up when anything here changed.</summary>
    public long Version
    {
        get;
        private set;
    }

    public LevelSharingState State
    {
        get;
        private set;
    }

    /// <summary>Why it is over, or empty.</summary>
    public string EndReason
    {
        get;
        private set;
    } = "";

    /// <summary>The <see cref="LevelPerson.Number" /> of the person at this program.</summary>
    public int Me
    {
        get;
    }

    /// <summary>Everybody, the host first.</summary>
    public ImmutableArray<LevelPerson> People
    {
        get;
        private set;
    } = [];

    /// <summary>
    ///     Whether guests may keep a copy. Whoever writes a level or a part of it to a file calls
    ///     <see cref="RequireSave" /> first. It is a rule for honest programs: what a guest can see they can also keep.
    /// </summary>
    public bool AllowsCopies
    {
        get;
        private set;
    }

    /// <summary>Whether this program may save the level.</summary>
    public bool MaySave => Me == HostNumber || AllowsCopies;

    public IReadOnlyDictionary<StableId, LevelHold> Holds => _holds;

    /// <summary>The latest, oldest first.</summary>
    public IReadOnlyList<LevelNotice> Notices => _notices;

    /// <summary>How many changes of this program the host has not answered yet.</summary>
    public int Unconfirmed
    {
        get;
        set;
    }

    /// <summary>What was done here and not sent yet. Written by <see cref="ILevelEditor" />, emptied by the multiplayer module.</summary>
    public List<LevelSharedEdit> Outbox
    {
        get;
    } = [];

    /// <summary>Who of the others last changed an object, by name. For sentences such as "Ann changed it after you".</summary>
    public Dictionary<StableId, string> ChangedBy
    {
        get;
    } = [];

    public bool IsActive => State != LevelSharingState.Ended;

    public LevelPerson? Find(int number)
    {
        return People.FirstOrDefault(person => person.Number == number);
    }

    /// <summary>
    ///     What somebody in another program does at this moment. It is the same one for as long as they are here. Null for the
    ///     users of this program, who have a <see cref="LevelSession.Work" />, and for whoever is gone.
    /// </summary>
    public LevelWork? WorkOf(int person, bool isAgent)
    {
        return _works.GetValueOrDefault((person, isAgent));
    }

    public string NameOf(LevelHold hold)
    {
        return Find(hold.Person)?.NameOf(hold.IsAgent) ?? "somebody else";
    }

    /// <summary>Refuses to write the level, or a part of it, to a file when it is somebody else's and they do not allow it.</summary>
    /// <exception cref="LevelEditException">Says whose level it is.</exception>
    public void RequireSave()
    {
        if (!MaySave)
        {
            var host = Find(HostNumber)?.Name;
            throw new LevelEditException("not_yours", $"This level belongs to {host ?? "somebody else"}, who does not allow keeping a copy. Nothing was saved.",
                host != null ? $"{host} can allow it with share-copies." : null);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // For ILevelEditor
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Refuses when this user may not change the level now.</summary>
    /// <exception cref="LevelEditException">They may only look, or the connection is gone.</exception>
    public void RequireBuild(LevelSession session)
    {
        if (State == LevelSharingState.Ended)
        {
            if (Me == HostNumber)
            {
                return;
            }

            throw new LevelEditException("not_connected", $"This level belongs to somebody else and the connection is gone. {EndReason}",
                "Join again, or leave it.");
        }

        var isAgent = session.Kind == LevelUserKind.Agent;
        if (Find(Me)?.AccessOf(isAgent) != LevelAccess.Build)
        {
            throw new LevelEditException("only_looking", $"{(isAgent ? "Agents of this person" : "You")} may only look at this level.",
                $"{Find(HostNumber)?.Name ?? "The host"} can allow building.");
        }
    }

    /// <summary>Refuses changes to what somebody else holds. Works on the state before or after the changes.</summary>
    /// <exception cref="LevelEditException">Names the holder.</exception>
    public void RequireFree(LevelDocument document, IEnumerable<Change> changes, LevelSession session)
    {
        if (HoldAgainst(document, changes, hold => ReferenceEquals(hold.Session, session)) is { } hold)
        {
            throw Held(document, hold);
        }
    }

    public LevelEditException Held(LevelDocument document, LevelHold hold)
    {
        var name = document.Registry.TryGetEntity(hold.Object, out var entity) ? document.NameOf(entity) : "The object";
        return new LevelEditException("held", $"{name} is being moved by {NameOf(hold)}.", "Try again when they let go.");
    }

    /// <summary>The first hold of somebody else that is in the way of these changes, or null.</summary>
    /// <param name="document">Where, before or after the changes.</param>
    /// <param name="changes">What is about to change or has changed.</param>
    /// <param name="isOwn">Whether a hold belongs to whoever makes the changes.</param>
    public LevelHold? HoldAgainst(LevelDocument document, IEnumerable<Change> changes, Func<LevelHold, bool> isOwn)
    {
        // Taking something out of a held group or putting it in changes the group.
        return HoldOver(document, changes.SelectMany(Touched), isOwn);

        static IEnumerable<StableId> Touched(Change change)
        {
            yield return change.EntityId;
            if (change.OldValue is GroupMember before)
            {
                yield return before.Group;
            }

            if (change.NewValue is GroupMember after)
            {
                yield return after.Group;
            }
        }
    }

    /// <summary>The first hold of somebody else on one of these objects or a group around it, or null.</summary>
    public LevelHold? HoldOver(LevelDocument document, IEnumerable<StableId> ids, Func<LevelHold, bool> isOwn)
    {
        return _holds.Count == 0 ? null : ids.Distinct().Select(id => HoldAround(document, id, isOwn)).FirstOrDefault(hold => hold != null);
    }

    /// <summary>What is in the way of holding these objects: like <see cref="HoldOver" />, and also a hold on something in them.</summary>
    public LevelHold? HoldInTheWay(LevelDocument document, IEnumerable<StableId> wanted, Func<LevelHold, bool> isOwn)
    {
        if (_holds.Count == 0)
        {
            return null;
        }

        var ids = wanted.ToHashSet();
        return ids.Select(id => HoldAround(document, id, isOwn)).FirstOrDefault(hold => hold != null)
               ?? _holds.Values.FirstOrDefault(hold => !isOwn(hold) && Around(document, hold.Object).Any(ids.Contains));
    }

    /// <summary>A new number for a drag of this program.</summary>
    public long NextDrag()
    {
        return ++_lastDrag;
    }

    public void Hold(LevelHold hold)
    {
        _holds[hold.Object] = hold;
        Version++;
    }

    /// <summary>Lets go of everything for which the condition is true. Returns whether there was anything.</summary>
    public bool Release(Func<LevelHold, bool> which)
    {
        var released = _holds.Values.Where(which).ToList();
        foreach (var hold in released)
        {
            _holds.Remove(hold.Object);
        }

        Version += released.Count > 0 ? 1 : 0;
        return released.Count > 0;
    }

    // ---------------------------------------------------------------------------------------------------------
    // For the multiplayer module
    // ---------------------------------------------------------------------------------------------------------

    public void SetPeople(ImmutableArray<LevelPerson> people, bool allowsCopies)
    {
        People = people;
        AllowsCopies = allowsCopies;
        Version++;
        foreach (var key in _works.Keys.Where(key => Find(key.Person) == null).ToList())
        {
            _works.Remove(key);
        }

        foreach (var person in people.Where(person => person.Number != Me))
        {
            Show(person, false);
            Show(person, true);
        }

        void Show(LevelPerson person, bool isAgent)
        {
            if (!_works.TryGetValue((person.Number, isAgent), out var work))
            {
                _works[(person.Number, isAgent)] = work = new LevelWork();
            }

            work.Show((isAgent ? person.AgentPresence : person.Presence).Pointer);
        }
    }

    public void Tell(string text, LevelSession? session = null)
    {
        _notices.Add(new LevelNotice(++_lastNotice, text, session));
        if (_notices.Count > KeptNotices)
        {
            _notices.RemoveAt(0);
        }

        Version++;
    }

    /// <summary>It is over. Holds and people are gone; the notices stay.</summary>
    public void End(string reason)
    {
        if (!IsActive)
        {
            return;
        }

        State = LevelSharingState.Ended;
        EndReason = reason;
        People = [.. People.Where(person => person.Number == Me)];
        _holds.Clear();
        _works.Clear();
        Outbox.Clear();
        Unconfirmed = 0;
        Tell(reason);
    }

    private LevelHold? HoldAround(LevelDocument document, StableId id, Func<LevelHold, bool> isOwn)
    {
        foreach (var around in Around(document, id))
        {
            if (_holds.TryGetValue(around, out var hold) && !isOwn(hold))
            {
                return hold;
            }
        }

        return null;
    }

    // The object and the groups it is in.
    private static IEnumerable<StableId> Around(LevelDocument document, StableId id)
    {
        for (var depth = 0; depth < DeepestGroup; depth++)
        {
            yield return id;
            if (!document.Registry.TryGetEntity(id, out var entity) || document.GroupOf(entity) is not { } group)
            {
                yield break;
            }

            id = document.IdOf(group);
        }
    }
}
