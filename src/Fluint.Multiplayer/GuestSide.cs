//
// GuestSide.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Multiplayer;

/// <summary>
///     A program that follows a level of somebody else. It keeps two things: the level as the host confirmed it, and the
///     list of its own requests that are not answered yet. What is on screen is always the first with the second on top.
/// </summary>
/// <remarks>
///     <para>
///         So a change shows at once. When a message arrives, only the objects it is about are put together again. When
///         the list is empty the screen is what the host confirmed, which is the same for everybody: nothing has to be
///         merged, and no mistake can stay.
///     </para>
///     <para>Used from the main thread only. Everything that takes the time as a number wants milliseconds.</para>
/// </remarks>
internal sealed class GuestSide(Line line, MapState map)
{
    private readonly Dictionary<StableId, SortedDictionary<string, object>> _confirmed = [];
    private readonly Dictionary<long, Drag> _drags = [];
    private readonly HashSet<LevelUndoStep> _refusedSteps = new(ReferenceEqualityComparer.Instance);
    private readonly List<Request> _sent = [];
    private readonly List<Request> _waiting = [];
    private Dictionary<StableId, SortedDictionary<string, object>>? _arriving;
    private WireHold[] _holds = [];
    private long _lastRequest;
    private (LevelPresence Person, LevelPresence Agent)? _look;
    private long _lookSent;
    private long _sequence;

    public Line Line => line;

    /// <summary>The level, once the host has said welcome.</summary>
    public LevelDocument? Document
    {
        get;
        private set;
    }

    /// <summary>Whether the whole level is here.</summary>
    public bool IsReady
    {
        get;
        private set;
    }

    /// <summary>Why the host ended it, or why the connection broke. Null while it lasts.</summary>
    public string? EndReason
    {
        get;
        private set;
    }

    private Registry Registry => Document!.Registry;

    private LevelSharing Sharing => Document!.Sharing!;

    public void Pump(long now)
    {
        if (EndReason != null)
        {
            return;
        }

        try
        {
            if (Document != null)
            {
                LetGoOfOrphans();
                CollectOwnEdits();
            }

            while (EndReason == null && line.TryRead(out var message))
            {
                Handle(message);
            }
        }
        catch (InvalidDataException exception)
        {
            line.Finish("Your program sent something that makes no sense.");
            End($"The host sent something that makes no sense: {exception.Message}");
        }

        if (EndReason == null && line.EndReason is { } reason)
        {
            End(reason);
        }

        if (EndReason != null || Document == null)
        {
            return;
        }

        SendRequests();
        SendLook(now);
        Sharing.Unconfirmed = _sent.Count + _waiting.Count;
        if (Sharing.Unconfirmed == 0 && IsReady)
        {
            _refusedSteps.Clear();
            Document.SavedRevision = Document.Revision; // The host has it. Nothing is lost when this copy closes.
        }
    }

    /// <summary>Sends what is still waiting, says goodbye and stops.</summary>
    public void Leave(string reasonForHost, string reasonHere)
    {
        if (EndReason != null)
        {
            return;
        }

        if (Document != null)
        {
            CollectOwnEdits();
            foreach (var request in _waiting)
            {
                Send(request);
            }

            _waiting.Clear();
        }

        line.Finish(reasonForHost);
        End(reasonHere, false);
    }

    private void End(string reason, bool isLost = true)
    {
        EndReason = reason;
        if (Document == null)
        {
            return;
        }

        var unanswered = isLost ? Unanswered() : null;
        foreach (var session in Document.Sessions)
        {
            if (session.History.Transaction is { Drag: not 0 and var drag })
            {
                LocalUsers.StopDrag(session, drag, null, reason);
            }
        }

        Sharing.End(unanswered == null ? reason : $"{reason} {unanswered}");
    }

    // Nobody can know whether the host still got them, only that it did not say so.
    private string? Unanswered()
    {
        var edits = _sent.Concat(_waiting).Where(request => request.Edits.Count > 0).ToList();
        if (edits.Count == 0)
        {
            return null;
        }

        const int most = 5;
        var lines = edits.Select(request => $"{request.Label} ({Names(request)})").Distinct().ToList();
        return $"These changes of yours were not confirmed and may be missing at the host: {string.Join(", ", lines.Take(most))}"
               + $"{(lines.Count > most ? $" and {lines.Count - most} more" : "")}.";

        string Names(Request request)
        {
            var names = request.Edits.Select(edit => NameOf(edit.Id)).Take(3).ToList();
            return string.Join(", ", names) + (request.Edits.Count > names.Count ? ", …" : "");
        }
    }

    private string NameOf(StableId id)
    {
        return Registry.TryGetEntity(id, out var entity) ? Document!.NameOf(entity)
            : _confirmed.TryGetValue(id, out var parts) && parts.Values.OfType<ObjectName>().FirstOrDefault() is { Value: { } name } ? name
            : "a deleted object";
    }

    // ---------------------------------------------------------------------------------------------------------
    // From the users here
    // ---------------------------------------------------------------------------------------------------------

    private void CollectOwnEdits()
    {
        foreach (var edit in Sharing.Outbox.ToList())
        {
            var isAgent = edit.Session.Kind == LevelUserKind.Agent;
            var drag = edit.Drag == 0 ? null : _drags.GetValueOrDefault(edit.Drag);
            switch (edit.Kind)
            {
                case LevelSharedEditKind.DragBegun:
                    _drags[edit.Drag] = new Drag(edit.Drag, edit.Session, edit.Label);
                    _waiting.Add(new Request(edit.Session, edit.Label, edit.Drag, new BeginDrag(0, isAgent, edit.Drag, [.. edit.Held])));
                    break;
                case LevelSharedEditKind.DragEnded:
                    _waiting.Add(new Request(edit.Session, edit.Label, edit.Drag, new EndDrag(edit.Drag)));
                    if (drag != null)
                    {
                        drag.IsOver = true;
                        drag.History = edit.History;
                    }

                    break;
                default:
                    var touched = edit.Changes.Select(change => change.EntityId).ToHashSet();
                    if (edit.Drag == 0 || drag != null)
                    {
                        Add(new Request(edit.Session, edit.Label, edit.Drag, null)
                        {
                            Edits = LevelParts.FromChanges(edit.Changes), Changes = edit.Changes, History = edit.History
                        });
                    }

                    // Usually this changes nothing. It does when a value only looks different, such as 0 and -0.
                    Show(touched);
                    break;
            }
        }

        Sharing.Outbox.Clear();
    }

    // A drag makes a new request in every frame. While the last one has not left yet, both become one.
    private void Add(Request request)
    {
        if (request.Edits.Count == 0)
        {
            return;
        }

        if (request.Drag != 0 && _waiting.LastOrDefault() is { Special: null } last && last.Drag == request.Drag)
        {
            last.Edits = LevelParts.Fold(last.Edits, request.Edits);
            last.Changes = EntityChanges.Net(last.Changes.Concat(request.Changes));
            if (last.Edits.Count == 0)
            {
                _waiting.Remove(last);
            }

            return;
        }

        _waiting.Add(request);
    }

    private void SendRequests()
    {
        while (_waiting.Count > 0 && _sent.Count < Limits.Unanswered)
        {
            var request = _waiting[0];
            _waiting.RemoveAt(0);
            if (Send(request) is { } problem)
            {
                TakeBack(request, problem);
            }
        }
    }

    /// <summary>Sends a request, or says why the host would never accept it.</summary>
    private string? Send(Request request)
    {
        if (request.Special is EndDrag end)
        {
            line.Send(end);
            Tidy(request.Drag, true);
            return null;
        }

        Message message = request.Special is BeginDrag begin
            ? begin with { Number = _lastRequest + 1 }
            : new EditRequest(_lastRequest + 1, request.IsAgent, request.Drag, [.. request.Edits.Select(edit => edit.ToWire())]);
        if (LevelParts.Problem(request.Edits) is { } problem)
        {
            return problem;
        }

        if (message.ToBytes().Length > Limits.GuestMessageBytes)
        {
            return "That is too much for one step in a shared level. Do it in smaller parts.";
        }

        request.Number = ++_lastRequest;
        _sent.Add(request);
        line.Send(message);
        return null;
    }

    private void SendLook(long now)
    {
        if (now - _lookSent < Limits.PresenceMilliseconds && _look != null)
        {
            return;
        }

        var person = LocalUsers.Presence(Document!, map, false);
        var agent = LocalUsers.Presence(Document!, map, true);
        if (_look == (person, agent))
        {
            return;
        }

        _look = (person, agent);
        _lookSent = now;
        line.Send(new Look(WirePresence.Of(person), WirePresence.Of(agent)));
    }

    // Whoever closed their session cannot let go themselves.
    private void LetGoOfOrphans()
    {
        foreach (var drag in LocalUsers.Orphans(Document!, Sharing).Select(hold => (hold.Drag, Session: hold.Session!)).Distinct().ToList())
        {
            Sharing.Release(hold => hold.Drag == drag.Drag && hold.Session == drag.Session);
            Sharing.Outbox.Add(new LevelSharedEdit(LevelSharedEditKind.DragEnded, drag.Session, "drag") { Drag = drag.Drag });
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // From the host
    // ---------------------------------------------------------------------------------------------------------

    private void Handle(Message message)
    {
        if (message is Bye bye)
        {
            End(Clip(bye.Reason));
            return;
        }

        if (message is Welcome welcome)
        {
            if (Document != null || !ulong.TryParse(welcome.Peer, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var peer) || peer == 0)
            {
                throw new InvalidDataException("A second welcome.");
            }

            Document = new LevelDocument(peer) { Sharing = new LevelSharing(LevelSharingState.Joined, welcome.You) };
            return;
        }

        if (Document == null)
        {
            throw new InvalidDataException("No welcome.");
        }

        switch (message)
        {
            case SnapshotPart part:
                Load(part);
                break;
            case Edited edited:
                Expect(edited.Sequence);
                Confirm(edited.Edits);
                Sharing.WorkOf(edited.Person, edited.Agent)?.Change(edited.Edits.Where(edit => !edit.Deleted).Select(edit => edit.Id), null);
                var name = Sharing.Find(edited.Person)?.NameOf(edited.Agent);
                foreach (var edit in edited.Edits)
                {
                    if (name != null)
                    {
                        Sharing.ChangedBy[edit.Id] = name;
                    }
                }

                break;
            case Accepted accepted:
                Accept(accepted);
                break;
            case Refused refused:
                if (_sent.Find(request => request.Number == refused.Number) is { } wrong)
                {
                    _sent.Remove(wrong);
                    TakeBack(wrong, Clip(refused.Reason));
                }

                break;
            case Released released:
                if (_drags.TryGetValue(released.Drag, out var drag))
                {
                    TakeBack(drag, Clip(released.Reason));
                }

                break;
            case Everybody everybody:
                Sharing.SetPeople(
                [
                    .. everybody.People.Select(person => new LevelPerson
                    {
                        Number = person.Number, Name = PersonNames.Clean(person.Name) ?? "somebody",
                        Color = MaterialColor.TryParse(person.Color, out var color) ? color.ToString() : "#cfd8dc",
                        Access = person.Access, AgentAccess = person.AgentAccess,
                        Presence = person.Presence.ToPresence(Sharing.Find(person.Number)?.Presence),
                        AgentPresence = person.AgentPresence.ToPresence(Sharing.Find(person.Number)?.AgentPresence)
                    })
                ], everybody.Copies);
                break;
            case Holding holding:
                _holds = holding.Holds;
                ShowHolds();
                break;
            default:
                throw new InvalidDataException("A message that only a guest sends.");
        }
    }

    // It is shown to the person, whatever the host wrote there.
    private static string Clip(string text)
    {
        return string.Concat(text.Take(300).Where(letter => !char.IsControl(letter)));
    }

    private void Expect(long sequence)
    {
        if (!IsReady || _arriving != null || sequence != _sequence + 1)
        {
            throw new InvalidDataException("A change is missing.");
        }

        _sequence = sequence;
    }

    private void Load(SnapshotPart part)
    {
        _arriving ??= [];
        foreach (var edit in part.Edits)
        {
            if (!edit.Created || !_arriving.TryAdd(edit.Id, LevelParts.Apply([], edit)!))
            {
                throw new InvalidDataException("An object that is there twice.");
            }
        }

        if (!part.Last)
        {
            return;
        }

        var touched = _confirmed.Keys.Concat(_arriving.Keys).Concat(_sent.Concat(_waiting).SelectMany(request => request.Edits).Select(edit => edit.Id)).ToHashSet();
        _confirmed.Clear();
        foreach (var (id, parts) in _arriving)
        {
            _confirmed.Add(id, parts);
        }

        _arriving = null;
        _sequence = part.Sequence;

        // What was refused has been said before. The rest of the answered ones is in the copy.
        foreach (var request in _sent.Where(request => request.Number <= part.Answered).ToList())
        {
            _sent.Remove(request);
            Keep(request);
        }

        Show(touched);
        IsReady = true;
    }

    private void Accept(Accepted accepted)
    {
        // The host answers in the order of the requests.
        if (_sent.FirstOrDefault() is not { } request || request.Number != accepted.Number)
        {
            throw new InvalidDataException("An answer to nothing.");
        }

        _sent.RemoveAt(0);
        if (accepted.Sequence != 0)
        {
            Expect(accepted.Sequence);
            Confirm(request.Edits);
            foreach (var edit in request.Edits)
            {
                Sharing.ChangedBy.Remove(edit.Id);
            }
        }

        Keep(request);
    }

    // Remembers what of a drag is really in the level, in case the rest of it is refused.
    private void Keep(Request request)
    {
        if (request.Drag != 0 && _drags.TryGetValue(request.Drag, out var drag))
        {
            drag.Accepted = EntityChanges.Net(drag.Accepted.Concat(request.Changes));
        }

        Tidy(request.Drag);
    }

    private void Tidy(long drag, bool endIsSent = false)
    {
        if (drag != 0 && _drags.TryGetValue(drag, out var info))
        {
            info.IsEndSent |= endIsSent;
            if (info.IsEndSent && _sent.All(request => request.Drag != drag))
            {
                _drags.Remove(drag);
            }
        }
    }

    private void Confirm(IReadOnlyList<ObjectEdit> edits)
    {
        foreach (var edit in edits)
        {
            if (LevelParts.Apply(_confirmed.GetValueOrDefault(edit.Id), edit) is { } parts)
            {
                _confirmed[edit.Id] = parts;
            }
            else
            {
                _confirmed.Remove(edit.Id);
            }
        }

        Show(edits.Select(edit => edit.Id));
    }

    /// <summary>Puts objects together again: what is confirmed, and on top of it the own requests in their order.</summary>
    private void Show(IEnumerable<StableId> touched)
    {
        var ids = touched as HashSet<StableId> ?? touched.ToHashSet();
        var wanted = ids.ToDictionary(id => id, id => _confirmed.TryGetValue(id, out var parts)
            ? new SortedDictionary<string, object>(parts, StringComparer.Ordinal)
            : null);
        foreach (var edit in _sent.Concat(_waiting).SelectMany(request => request.Edits).Where(edit => ids.Contains(edit.Id)))
        {
            wanted[edit.Id] = LevelParts.Apply(wanted[edit.Id], edit);
        }

        foreach (var (id, parts) in wanted)
        {
            LevelParts.Make(Registry, id, parts);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Refusals
    // ---------------------------------------------------------------------------------------------------------

    private void TakeBack(Request request, string reason)
    {
        if (request.Drag != 0 && _drags.TryGetValue(request.Drag, out var drag))
        {
            TakeBack(drag, reason, request);
            return;
        }

        TakeBack(request.History);
        Show(request.Edits.Select(edit => edit.Id));
        Sharing.Tell($"\"{request.Label}\" was taken back: {reason}", request.Session);
    }

    // A drag is one step for the person who does it, so it is refused as one. Only its end is still sent.
    private void TakeBack(Drag drag, string reason, Request? cause = null)
    {
        var refused = _sent.Concat(_waiting).Where(request => request.Drag == drag.Number && request.Special is not EndDrag).Append(cause).OfType<Request>().ToList();
        _sent.RemoveAll(refused.Contains);
        _waiting.RemoveAll(refused.Contains);
        Show(refused.SelectMany(request => request.Edits).Select(edit => edit.Id));

        // What was accepted before stays where it is, and can be undone.
        var done = LocalUsers.StepOf(drag.Label, drag.Accepted);
        if (drag.IsOver)
        {
            TakeBack(drag.History);
            LocalUsers.Remember(drag.Session, done);
        }
        else
        {
            LocalUsers.StopDrag(drag.Session, drag.Number, done, reason);
        }

        Sharing.Release(hold => hold.Session == drag.Session && hold.Drag == drag.Number);
        ShowHolds();
        Sharing.Tell(done == null
            ? $"\"{drag.Label}\" was taken back: {reason}"
            : $"\"{drag.Label}\" was stopped: {reason} What was done until then stays and can be undone.", drag.Session);
        _drags.Remove(drag.Number);
    }

    // Somebody can undo a change before it is refused, and then the undo is refused as well. The step must not come back.
    private void TakeBack(LevelHistoryMove? move)
    {
        if (move == null)
        {
            return;
        }

        (move.Taken != null && _refusedSteps.Contains(move.Taken) ? move with { Taken = null } : move).TakeBack();
        if (move.Added != null)
        {
            _refusedSteps.Add(move.Added);
        }
    }

    // The own holds are known here before the host knows them.
    private void ShowHolds()
    {
        Sharing.Release(hold => hold.Session == null);
        foreach (var hold in _holds.Where(hold => hold.Person != Sharing.Me && !Sharing.Holds.ContainsKey(hold.Object)))
        {
            Sharing.Hold(new LevelHold(hold.Object, hold.Person, hold.Agent, 0));
        }
    }

    private sealed class Request(LevelSession session, string label, long drag, Message? special)
    {
        /// <summary>0 until it was sent.</summary>
        public long Number
        {
            get;
            set;
        }

        public LevelSession Session => session;

        public string Label => label;

        public long Drag => drag;

        public bool IsAgent => session.Kind == LevelUserKind.Agent;

        /// <summary>The begin or end of a drag, or null for an edit.</summary>
        public Message? Special => special;

        public IReadOnlyList<ObjectEdit> Edits
        {
            get;
            set;
        } = [];

        /// <summary>The same for the undo history.</summary>
        public IReadOnlyList<Change> Changes
        {
            get;
            set;
        } = [];

        public LevelHistoryMove? History
        {
            get;
            init;
        }
    }

    private sealed class Drag(long number, LevelSession session, string label)
    {
        public long Number => number;

        public LevelSession Session => session;

        public string Label => label;

        public IReadOnlyList<Change> Accepted
        {
            get;
            set;
        } = [];

        public LevelHistoryMove? History
        {
            get;
            set;
        }

        public bool IsOver
        {
            get;
            set;
        }

        public bool IsEndSent
        {
            get;
            set;
        }
    }
}
