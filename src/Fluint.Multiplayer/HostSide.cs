//
// HostSide.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Multiplayer;

/// <summary>
///     The program that has the level. It decides the order: every change, its own or a guest's, gets the next number and
///     goes to everybody in that order.
/// </summary>
/// <remarks>
///     <para>
///         A guest is asked nothing and believed nothing. Whether they may build, whether somebody holds the object and
///         whether it still is what they saw when they changed it, is looked up here for every single request.
///     </para>
///     <para>Used from the main thread only. Everything that takes the time as a number wants milliseconds.</para>
/// </remarks>
internal sealed class HostSide
{
    // Told apart by people who see colours differently, and visible on a dark background.
    private static readonly string[] Colors =
    [
        "#3ea2ff", "#ff9f43", "#2ecc9a", "#e86af0", "#f7d154", "#ff6b6b", "#7ee0ff", "#b8e05a",
        "#c39bff", "#ff8fc2", "#5ad1c8", "#d9a066", "#8fa8ff", "#a3f0b5", "#ffb3a0", "#cfd8dc"
    ];

    private readonly TimeProvider _clock;
    private readonly List<Guest> _guests = [];
    private readonly Dictionary<long, LocalDrag> _localDrags = [];
    private readonly MapState _map;
    private readonly IPrefabs? _prefabs;
    private bool _allowsCopies;
    private bool _holdsChanged;
    private long _holdsSent;
    private bool _peopleChanged;
    private long _peopleSent;
    private int _lastNumber = LevelSharing.HostNumber;
    private int _next;

    public HostSide(LevelDocument document, MapState map, string name, IPrefabs? prefabs = null, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        Document = document;
        _map = map;
        _prefabs = prefabs;
        Name = name;
        Sharing = new LevelSharing(LevelSharingState.Hosting, LevelSharing.HostNumber);
        document.Sharing = Sharing;
        ShowPeople();
    }

    public LevelDocument Document
    {
        get;
    }

    public LevelSharing Sharing
    {
        get;
    }

    public string Name
    {
        get;
    }

    /// <summary>The number of the newest change.</summary>
    public long Sequence
    {
        get;
        private set;
    }

    private Registry Registry => Document.Registry;

    // ---------------------------------------------------------------------------------------------------------
    // What the person decides
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Lets somebody in who knew the code.</summary>
    public void Welcome(Line line, string name, long now)
    {
        if (_guests.Count >= Limits.Guests)
        {
            line.Finish("The level is full.");
            return;
        }

        var used = Sharing.People.Select(person => person.Color).ToHashSet();
        var guest = new Guest(line, ++_lastNumber, DrawPeer(), now)
        {
            Name = PersonNames.Unique(name, _guests.Select(other => other.Name).Append(Name)),
            Color = Colors.First(color => !used.Contains(color))
        };
        _guests.Add(guest);
        line.Send(new Welcome(guest.Number, guest.Peer.ToString("x")));

        // Before the copy is taken, everything that is not in it yet has to have its number.
        SendOwnEdits(now);
        SendSnapshot(guest);
        ShowPeople();
        _holdsChanged = true;
        Sharing.Tell($"{guest.Name} joined and can look.");
    }

    public void Allow(int number, LevelAccess access, bool agents)
    {
        var guest = Find(number);
        if (agents)
        {
            guest.AgentAccess = access;
        }
        else
        {
            guest.Access = access;
        }

        foreach (var (drag, info) in guest.Drags.Where(pair => guest.AccessOf(pair.Value.IsAgent) != LevelAccess.Build).ToList())
        {
            StopDrag(guest, drag, info.IsAgent ? $"{Name} does not let your agents build." : $"{Name} lets you only look now.");
        }

        ShowPeople();
    }

    public void AllowCopies(bool allowed)
    {
        _allowsCopies = allowed;
        ShowPeople();
    }

    public void Remove(int number)
    {
        var guest = Find(number);
        guest.Line.Finish($"{Name} removed you from the level.");
        Forget(guest, $"{guest.Name} was removed.");
    }

    /// <summary>Says goodbye to everybody. The level stays here.</summary>
    public void Stop(string reasonForGuests, string reasonHere)
    {
        // What was done up to now still belongs to the shared level.
        SendOwnEdits(0);
        foreach (var guest in _guests)
        {
            guest.Line.Finish(reasonForGuests);
        }

        _guests.Clear();
        Sharing.End(reasonHere);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Every frame
    // ---------------------------------------------------------------------------------------------------------

    public void Pump(long now)
    {
        SendOwnEdits(now);
        StopForgottenDrags(now);
        Listen(now);
        foreach (var guest in _guests.Where(guest => guest.Line.IsEnded).ToList())
        {
            Forget(guest, $"{guest.Name} left. {guest.Line.EndReason}");
        }

        FollowOwnPresence();
        SendNews(now);
        foreach (var guest in _guests.Where(guest => guest.Line.NeedsSnapshot))
        {
            SendSnapshot(guest);
        }
    }

    private void SendOwnEdits(long now)
    {
        foreach (var edit in Sharing.Outbox)
        {
            if (edit.Drag != 0)
            {
                // Everything somebody does with a drag shows that they have not forgotten it.
                _localDrags[edit.Drag] = new LocalDrag(edit.Session, now);
            }

            switch (edit.Kind)
            {
                case LevelSharedEditKind.Change:
                    var edits = LevelParts.FromChanges(edit.Changes);
                    foreach (var item in edits)
                    {
                        Sharing.ChangedBy.Remove(item.Id);
                    }

                    if (edits.Count > 0)
                    {
                        Broadcast(edits, LevelSharing.HostNumber, edit.Session.Kind == LevelUserKind.Agent, null);
                    }

                    break;
                case LevelSharedEditKind.DragEnded:
                    _localDrags.Remove(edit.Drag);
                    _holdsChanged = true;
                    break;
                default:
                    _holdsChanged = true;
                    break;
            }
        }

        Sharing.Outbox.Clear();
    }

    private void Broadcast(List<ObjectEdit> edits, int person, bool isAgent, Guest? author)
    {
        Sequence++;
        if (_guests.All(guest => guest == author))
        {
            return;
        }

        var message = new Edited(Sequence, person, isAgent, [.. edits.Select(edit => edit.ToResult())]);
        var isTooLong = message.ToBytes().Length > Limits.HostMessageBytes;
        foreach (var guest in _guests.Where(guest => guest != author))
        {
            if (isTooLong)
            {
                SendSnapshot(guest);
            }
            else
            {
                guest.Line.Send(message);
            }
        }
    }

    private void SendSnapshot(Guest guest)
    {
        guest.Line.SendSnapshot(Registry.TakeSnapshot(), Sequence, guest.Answered);
    }

    // One message of each guest after the other, so that nobody has to wait for somebody who sends a lot.
    private void Listen(long now)
    {
        var begin = _clock.GetTimestamp();
        var quiet = 0;
        while (quiet < _guests.Count && _clock.GetElapsedTime(begin).TotalMilliseconds < Limits.TimePerFrame)
        {
            _next = (_next + 1) % _guests.Count;
            var guest = _guests[_next];
            if (guest.Line.IsEnded || guest.NotBefore > now || !guest.Line.TryRead(out var message))
            {
                quiet++;
                continue;
            }

            quiet = 0;
            var start = _clock.GetTimestamp();
            try
            {
                Handle(guest, message, now);
            }
            catch (InvalidDataException exception)
            {
                guest.Line.Finish($"Your program sent something that is not allowed: {exception.Message}");
                Forget(guest, $"{guest.Name} was disconnected: {exception.Message}");
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Whatever a guest managed to break, it is their connection that ends and not this program.
                guest.Line.Finish("Your change caused a fault in the host's program.");
                Forget(guest, $"{guest.Name} was disconnected, because a change of theirs caused a fault: {exception.Message}");
            }

            // Somebody whose requests take long gets at most half of the time.
            guest.NotBefore = now + 2 * (long)_clock.GetElapsedTime(start).TotalMilliseconds;
        }
    }

    private void Handle(Guest guest, Message message, long now)
    {
        switch (message)
        {
            case BeginDrag begin:
                Expect(guest, begin.Number);
                Begin(guest, begin, now);
                break;
            case EditRequest edit:
                Expect(guest, edit.Number);
                Edit(guest, edit, now);
                break;
            case EndDrag end:
                guest.RefusedDrags.Remove(end.Drag);
                if (guest.Drags.Remove(end.Drag))
                {
                    LetGo(guest, end.Drag);
                }

                break;
            case Look look:
                guest.Presence = look.Person.ToPresence(guest.Presence);
                guest.AgentPresence = look.Agent.ToPresence(guest.AgentPresence);
                _peopleChanged = true;
                break;
            case Bye bye:
                guest.Line.End(PersonNames.Clean(bye.Reason) ?? "");
                break;
            default:
                throw new InvalidDataException("A message that only a host sends.");
        }
    }

    private static void Expect(Guest guest, long number)
    {
        if (number != guest.Answered + 1)
        {
            throw new InvalidDataException("A request is missing.");
        }

        guest.Answered = number;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Requests
    // ---------------------------------------------------------------------------------------------------------

    private void Begin(Guest guest, BeginDrag begin, long now)
    {
        if (begin.Drag <= 0 || guest.Drags.ContainsKey(begin.Drag) || guest.RefusedDrags.Contains(begin.Drag))
        {
            throw new InvalidDataException("A drag that began twice.");
        }

        var reason = AccessProblem(guest, begin.Agent)
                     ?? (guest.Drags.Count >= Limits.DragsPerGuest
                         || Sharing.Holds.Values.Count(hold => hold.Person == guest.Number) + begin.Objects.Length > Limits.HeldPerGuest
                         ? "That is too much to hold at once."
                         : null);
        if (reason == null)
        {
            var gone = begin.Objects.FirstOrDefault(id => !Registry.TryGetEntity(id, out _));
            reason = !gone.IsNone ? "Somebody deleted it."
                : Sharing.HoldInTheWay(Document, begin.Objects, hold => IsOwn(guest, hold, begin.Drag)) is { } hold ? Sharing.Held(Document, hold).Message
                : null;
        }

        if (reason != null)
        {
            Refuse(guest, begin.Number, begin.Drag, reason);
            return;
        }

        guest.Drags.Add(begin.Drag, new GuestDrag(begin.Agent, now));
        foreach (var id in begin.Objects)
        {
            Sharing.Hold(new LevelHold(id, guest.Number, begin.Agent, begin.Drag));
        }

        _holdsChanged = true;
        guest.Line.Send(new Accepted(begin.Number, 0));
    }

    private void Edit(Guest guest, EditRequest request, long now)
    {
        if (request.Drag != 0)
        {
            if (guest.RefusedDrags.Contains(request.Drag))
            {
                return; // They know already, or will in a moment.
            }

            if (!guest.Drags.TryGetValue(request.Drag, out var drag) || drag.IsAgent != request.Agent)
            {
                throw new InvalidDataException("A drag that never began.");
            }

            guest.Drags[request.Drag] = drag with { LastActive = now };
        }

        var growth = 0L;
        if ((AccessProblem(guest, request.Agent) ?? request.Problem ?? Problem(guest, request, out growth)) is { } reason)
        {
            Refuse(guest, request.Number, request.Drag, reason);
            return;
        }

        if (Apply(request.Edits) is { } problem)
        {
            Refuse(guest, request.Number, request.Drag, problem);
            return;
        }

        guest.Growth += growth;
        Remember(guest, request);
        Sharing.WorkOf(guest.Number, request.Agent)?.Change(request.Edits.Where(edit => !edit.Deleted).Select(edit => edit.Id), null);
        Broadcast([.. request.Edits], guest.Number, request.Agent, guest);
        guest.Line.Send(new Accepted(request.Number, Sequence));
    }

    private string? AccessProblem(Guest guest, bool isAgent)
    {
        return guest.AccessOf(isAgent) == LevelAccess.Build ? null
            : isAgent ? $"{Name} does not let your agents build."
            : $"{Name} lets you only look.";
    }

    private string? Problem(Guest guest, EditRequest request, out long growth)
    {
        growth = 0;
        var touched = new HashSet<StableId>();
        var created = 0;
        foreach (var edit in request.Edits)
        {
            touched.Add(edit.Id);
            var present = LevelParts.Read(Registry, edit.Id);
            if (edit.Created)
            {
                created++;
                if (present != null)
                {
                    return "An object with this id exists already.";
                }

                // Only ids that nobody else can ever give to something, or what they deleted themselves and bring back.
                var isTheirs = edit.Id.Peer == guest.Peer && edit.Id.Sequence is > 0 and < Limits.Sequence;
                if (!isTheirs && !guest.Deleted.Contains(edit.Id))
                {
                    return "The id of a new object is not one of yours.";
                }
            }
            else if (present == null)
            {
                return $"{WhoChanged(guest, edit.Id)} deleted it.";
            }

            if (edit.Deleted && (present!.Count != edit.Parts.Count || edit.Parts.Any(part => !present.ContainsKey(part.Name))))
            {
                return $"{WhoChanged(guest, edit.Id)} changed {NameOf(edit.Id)} at the same moment.";
            }

            foreach (var part in edit.Parts)
            {
                var old = present?.GetValueOrDefault(part.Name);
                var text = old == null ? null : LevelParts.TextOf(old);

                // It has to be what they saw. Otherwise they would overwrite something they do not know about.
                if ((text == null ? null : LevelParts.Fingerprint(text)) != part.Was)
                {
                    return $"{WhoChanged(guest, edit.Id)} changed {NameOf(edit.Id)} at the same moment.";
                }

                growth += (part.Text?.Length ?? 0) - (text?.Length ?? 0);
                AddGroup(old);
                AddGroup(part.Value);
            }
        }

        return Registry.EntityCount + created > Limits.Objects ? "The level is full."
            : growth > 0 && guest.Growth + growth > Limits.GrowthPerGuest ? "You have added too much to this level."
            : Sharing.HoldOver(Document, touched, hold => IsOwn(guest, hold, request.Drag)) is { } hold ? Sharing.Held(Document, hold).Message
            : null;

        // Taking something out of a group that somebody drags, or putting it in, changes what they drag.
        void AddGroup(object? value)
        {
            if (value is GroupMember member)
            {
                touched.Add(member.Group);
            }
        }
    }

    /// <summary>Changes the level, or leaves it as it was and says why.</summary>
    private string? Apply(IReadOnlyList<ObjectEdit> edits)
    {
        using var recorder = new ChangeRecorder(Registry);
        var hasCopies = _prefabs != null && edits.Any(edit => edit.Parts.Any(part => part.Value is PrefabLink or Grown));
        if (hasCopies)
        {
            _prefabs!.Update(Document);
        }

        var (hidden, prefabs) = (Document.Prefabs.Excess.Count, Document.Prefabs.Contents.Count);
        try
        {
            foreach (var edit in edits)
            {
                LevelParts.Apply(Registry, edit);
            }

            var problem = ProblemWithCircles(edits) ?? (hasCopies ? ProblemWithCopies(hidden, prefabs) : null);
            if (problem != null)
            {
                TakeBack();
                _prefabs?.Update(Document);
            }

            return problem;
        }
        catch
        {
            TakeBack();
            throw;
        }

        void TakeBack()
        {
            var done = recorder.Drain();
            recorder.Dispose();
            foreach (var change in done.Reverse())
            {
                Registry.Apply(change.Invert());
            }
        }
    }

    // Two people can each let their thing grow on that of the other at the same moment. The second one is refused.
    private string? ProblemWithCircles(IReadOnlyList<ObjectEdit> edits)
    {
        var links = new GrowthLinks(Document);
        return edits.Where(edit => edit.Parts.Any(part => part.Value is GrownOn or GroupMember)).Select(edit => links.CircleThrough(edit.Id)).FirstOrDefault(circle => circle != null);
    }

    // Here and not in the editor, which a guest need not have. Which copies are too many is decided by their ids, so without
    // this a guest could make the host's own disappear. The reasons do not say what files the host has.
    private string? ProblemWithCopies(int hidden, int prefabs)
    {
        _prefabs!.Update(Document);
        var state = Document.Prefabs;
        if (state.Excess.Count > hidden)
        {
            return "The copies in this level would have too many objects.";
        }

        if (state.Contents.Count > Limits.Prefabs && state.Contents.Count > prefabs)
        {
            return "The level would use too many different prefabs.";
        }

        if (Document.Path is { } path && LevelFiles.IsPrefab(path))
        {
            try
            {
                _prefabs.CheckCycle(Document, path);
            }
            catch (LevelEditException)
            {
                return "The prefab would contain itself.";
            }
        }

        return null;
    }

    private void Remember(Guest guest, EditRequest request)
    {
        if (Sharing.ChangedBy.Count + request.Edits.Count > Limits.NamesRemembered)
        {
            Sharing.ChangedBy.Clear(); // Only for the wording of messages.
        }

        foreach (var edit in request.Edits)
        {
            Sharing.ChangedBy[edit.Id] = guest.NameOf(request.Agent);
            if (edit.Deleted)
            {
                guest.RememberDeleted(edit.Id);
            }
        }
    }

    private void Refuse(Guest guest, long number, long drag, string reason)
    {
        if (drag != 0)
        {
            guest.Drags.Remove(drag);
            guest.RefusedDrags.Add(drag);
            LetGo(guest, drag);
            if (guest.RefusedDrags.Count > Limits.RefusedDragsRemembered)
            {
                throw new InvalidDataException("Drags that never end.");
            }
        }

        guest.Line.Send(new Refused(number, reason));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Holds
    // ---------------------------------------------------------------------------------------------------------

    private static bool IsOwn(Guest guest, LevelHold hold, long drag)
    {
        return hold.Person == guest.Number && drag != 0 && hold.Drag == drag;
    }

    private void LetGo(Guest guest, long drag)
    {
        _holdsChanged |= Sharing.Release(hold => hold.Person == guest.Number && hold.Drag == drag);
    }

    private void StopDrag(Guest guest, long drag, string reason)
    {
        guest.Drags.Remove(drag);
        guest.RefusedDrags.Add(drag);
        LetGo(guest, drag);
        guest.Line.Send(new Released(drag, reason));
    }

    // An agent can stop in the middle of a drag without anybody noticing. A person has the mouse button in their hand.
    private void StopForgottenDrags(long now)
    {
        const string reason = "It was held for too long without being moved.";
        foreach (var guest in _guests)
        {
            foreach (var drag in guest.Drags.Where(pair => pair.Value.IsAgent && IsForgotten(pair.Value.LastActive)).Select(pair => pair.Key).ToList())
            {
                StopDrag(guest, drag, reason);
            }
        }

        foreach (var (drag, (session, lastActive)) in _localDrags.ToList())
        {
            var isGone = !Document.Sessions.Contains(session);
            if (!isGone && (session.Kind != LevelUserKind.Agent || !IsForgotten(lastActive)))
            {
                continue;
            }

            _localDrags.Remove(drag);
            LocalUsers.StopDrag(session, drag, LocalUsers.StepOf(session.History.Transaction?.Label ?? "drag", session.History.Transaction?.Changes ?? []), reason);
            if (Sharing.Release(hold => hold.Session == session))
            {
                _holdsChanged = true;
                Sharing.Tell(reason, session);
            }
        }

        bool IsForgotten(long lastActive)
        {
            return now - lastActive >= Limits.AgentHoldSeconds * 1000;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // People
    // ---------------------------------------------------------------------------------------------------------

    private void FollowOwnPresence()
    {
        if (Sharing.Find(LevelSharing.HostNumber) is { } me
            && (!me.Presence.Equals(LocalUsers.Presence(Document, _map, false)) || !me.AgentPresence.Equals(LocalUsers.Presence(Document, _map, true))))
        {
            _peopleChanged = true;
        }
    }

    // Cameras and selections change all the time, and with many people everybody hears about everybody.
    private void SendNews(long now)
    {
        if (_peopleChanged && now - _peopleSent >= Limits.PresenceMilliseconds)
        {
            _peopleSent = now;
            ShowPeople();
        }

        if (_holdsChanged && now - _holdsSent >= Math.Min(Sharing.Holds.Count / 10, 1000))
        {
            _holdsChanged = false;
            _holdsSent = now;
            var message = new Holding([.. Sharing.Holds.Values.Select(hold => new WireHold(hold.Object, hold.Person, hold.IsAgent))]);
            foreach (var guest in _guests)
            {
                guest.Line.Send(message);
            }
        }
    }

    // At once, because after a change of rights nobody should have to wait.
    private void ShowPeople()
    {
        _peopleChanged = false;
        var me = new LevelPerson
        {
            Number = LevelSharing.HostNumber, Name = Name, Color = Colors[0], Access = LevelAccess.Build, AgentAccess = LevelAccess.Build,
            Presence = LocalUsers.Presence(Document, _map, false), AgentPresence = LocalUsers.Presence(Document, _map, true)
        };
        Sharing.SetPeople([me, .. _guests.Select(guest => guest.ToPerson())], _allowsCopies);
        var message = new Everybody(
        [
            .. Sharing.People.Select(person => new WirePerson(person.Number, person.Name, person.Color, person.Access, person.AgentAccess,
                WirePresence.Of(person.Presence), WirePresence.Of(person.AgentPresence)))
        ], _allowsCopies);
        foreach (var guest in _guests)
        {
            guest.Line.Send(message);
        }
    }

    private void Forget(Guest guest, string notice)
    {
        if (!_guests.Remove(guest))
        {
            return;
        }

        _holdsChanged |= Sharing.Release(hold => hold.Person == guest.Number);
        ShowPeople();
        Sharing.Tell(notice);
    }

    private Guest Find(int number)
    {
        return _guests.FirstOrDefault(guest => guest.Number == number)
               ?? throw new LevelEditException("no_such_person", number == LevelSharing.HostNumber ? "That is you." : $"Nobody here has the number {number}.",
                   "share-people shows the numbers.");
    }

    private string NameOf(StableId id)
    {
        return Registry.TryGetEntity(id, out var entity) ? Document.NameOf(entity) : "it";
    }

    private string WhoChanged(Guest asking, StableId id)
    {
        var name = Sharing.ChangedBy.GetValueOrDefault(id, Name);
        return name == asking.NameOf(false) ? "You" : name;
    }

    private ulong DrawPeer()
    {
        while (true)
        {
            var peer = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(sizeof(ulong)));
            if (peer != 0 && peer != Registry.PeerId && _guests.All(guest => guest.Peer != peer))
            {
                return peer;
            }
        }
    }

    private readonly record struct GuestDrag(bool IsAgent, long LastActive);

    private readonly record struct LocalDrag(LevelSession Session, long LastActive);

    private sealed class Guest(Line line, int number, ulong peer, long now)
    {
        private readonly Queue<StableId> _deletedOrder = [];

        public Line Line => line;

        public int Number => number;

        /// <summary>The first half of the ids of everything they create.</summary>
        public ulong Peer => peer;

        public required string Name
        {
            get;
            init;
        }

        public required string Color
        {
            get;
            init;
        }

        // Everybody starts with looking, and so do their agents.
        public LevelAccess Access
        {
            get;
            set;
        }

        public LevelAccess AgentAccess
        {
            get;
            set;
        }

        public LevelPresence Presence
        {
            get;
            set;
        } = LevelPresence.None;

        public LevelPresence AgentPresence
        {
            get;
            set;
        } = LevelPresence.None;

        /// <summary>The newest request that was answered.</summary>
        public long Answered
        {
            get;
            set;
        }

        public Dictionary<long, GuestDrag> Drags
        {
            get;
        } = [];

        public HashSet<long> RefusedDrags
        {
            get;
        } = [];

        public HashSet<StableId> Deleted
        {
            get;
        } = [];

        /// <summary>How much text they have added, less what they have removed.</summary>
        public long Growth
        {
            get;
            set;
        }

        public long NotBefore
        {
            get;
            set;
        } = now;

        public LevelAccess AccessOf(bool isAgent)
        {
            return ToPerson().AccessOf(isAgent);
        }

        public string NameOf(bool isAgent)
        {
            return ToPerson().NameOf(isAgent);
        }

        public LevelPerson ToPerson()
        {
            return new LevelPerson
            {
                Number = Number, Name = Name, Color = Color, Access = Access, AgentAccess = AgentAccess,
                Presence = Presence, AgentPresence = AgentPresence
            };
        }

        public void RememberDeleted(StableId id)
        {
            if (Deleted.Add(id))
            {
                _deletedOrder.Enqueue(id);
            }

            if (_deletedOrder.Count > Limits.DeletedRemembered)
            {
                Deleted.Remove(_deletedOrder.Dequeue());
            }
        }
    }
}
