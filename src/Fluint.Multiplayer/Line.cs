//
// Line.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Ecs;

namespace Fluint.Multiplayer;

/// <summary>
///     The two queues between the main thread and one connection. Nothing here waits, so the main thread is never held up
///     by the other side.
/// </summary>
/// <param name="isStrict">Whether the other side is a guest, whose values have to respect the limits.</param>
internal sealed class Line(bool isStrict)
{
    private readonly Lock _gate = new();
    private readonly Queue<(Message Message, int Size)> _incoming = [];
    private readonly LinkedList<Outgoing> _outgoing = [];
    private readonly SemaphoreSlim _ready = new(0);
    private int _incomingBytes;
    private int _editBytes;
    private int _edits;
    private int _others;
    private bool _isBehind;
    private bool _isFinished;
    private IEnumerator<byte[]>? _sending;

    /// <summary>Why the connection is over, or null.</summary>
    public string? EndReason
    {
        get;
        private set;
    }

    public bool IsEnded => EndReason != null;

    /// <summary>
    ///     The other side reads too slowly: changes for it were dropped, and everything that was still waiting has been
    ///     sent. Now it needs the level as it is.
    /// </summary>
    public bool NeedsSnapshot
    {
        get
        {
            lock (_gate)
            {
                return _isBehind && _outgoing.Count == 0 && _sending == null && !_isFinished;
            }
        }
    }

    /// <summary>Whether everything has been handed to the connection.</summary>
    public bool IsEmpty
    {
        get
        {
            lock (_gate)
            {
                return _outgoing.Count == 0 && _sending == null;
            }
        }
    }

    public bool HasRoom
    {
        get
        {
            lock (_gate)
            {
                return _incomingBytes < Limits.WaitingBytes && _incoming.Count < Limits.WaitingMessages;
            }
        }
    }

    /// <summary>The first reason counts.</summary>
    public void End(string reason)
    {
        lock (_gate)
        {
            EndReason ??= reason;
            _outgoing.Clear();
            _isFinished = true;
        }

        _ready.Release();
    }

    /// <summary>Says goodbye after everything that is still waiting, and nothing after that.</summary>
    public void Finish(string reason)
    {
        Send(new Bye(reason));
        lock (_gate)
        {
            _isFinished = true;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Out
    // ---------------------------------------------------------------------------------------------------------

    public void Send(Message message)
    {
        // Only the newest list of people counts, but an answer to a request must never be lost.
        var kind = message switch
        {
            Edited or Accepted => OutgoingKind.Edit,
            Everybody => OutgoingKind.People,
            Holding => OutgoingKind.Holds,
            Look => OutgoingKind.Look,
            _ => OutgoingKind.Answer
        };
        var size = kind == OutgoingKind.Edit ? message.ToBytes().Length : 0;
        Enqueue(new Outgoing(kind, size, () => [message.ToBytes()]));
    }

    /// <summary>Sends the whole level. It is written as text by the thread that sends, piece by piece.</summary>
    public void SendSnapshot(RegistrySnapshot snapshot, long sequence, long answered)
    {
        lock (_gate)
        {
            _isBehind = false;
            DropEdits(); // All of them are in it.
        }

        Enqueue(new Outgoing(OutgoingKind.Edit, 0, () => Snapshots.Write(snapshot, sequence, answered)));
    }

    /// <summary>The next thing to send. False when there is nothing at this moment.</summary>
    public bool TryTake(out byte[] bytes)
    {
        while (true)
        {
            if (_sending == null)
            {
                lock (_gate)
                {
                    if (_outgoing.First is not { } first)
                    {
                        bytes = [];
                        return false;
                    }

                    _outgoing.RemoveFirst();
                    Count(first.Value, -1);
                    _sending = first.Value.Parts().GetEnumerator();
                }
            }

            if (_sending.MoveNext())
            {
                bytes = _sending.Current;
                return true;
            }

            _sending = null;
        }
    }

    /// <summary>Waits for something to send. False after the last thing was sent.</summary>
    public async Task<bool> WaitAsync(TimeSpan longest, CancellationToken cancellation)
    {
        lock (_gate)
        {
            if (_outgoing.Count > 0)
            {
                return true;
            }

            if (_isFinished)
            {
                return false;
            }
        }

        await _ready.WaitAsync(longest, cancellation).ConfigureAwait(false);
        return true;
    }

    private void Enqueue(Outgoing item)
    {
        lock (_gate)
        {
            if (_isFinished || (_isBehind && item.Kind == OutgoingKind.Edit))
            {
                return;
            }

            if (item.Kind is OutgoingKind.People or OutgoingKind.Holds or OutgoingKind.Look && _outgoing.FirstOrDefault(other => other.Kind == item.Kind) is { } older)
            {
                _outgoing.Remove(older);
                Count(older, -1);
            }

            _outgoing.AddLast(item);
            Count(item, 1);
            if (_editBytes > Limits.BehindBytes || _edits > Limits.BehindMessages)
            {
                FallBehind();
            }

            if (_others > Limits.BehindMessages)
            {
                EndReason ??= "They do not read what is sent to them.";
                _outgoing.Clear();
                _isFinished = true;
            }
        }

        _ready.Release();
    }

    /// <summary>Stops telling the other side about changes. It gets a new copy when it has read what is left.</summary>
    internal void FallBehind()
    {
        lock (_gate)
        {
            _isBehind = true;
            DropEdits();
        }
    }

    private void DropEdits()
    {
        foreach (var edit in _outgoing.Where(other => other.Kind == OutgoingKind.Edit).ToList())
        {
            _outgoing.Remove(edit);
            Count(edit, -1);
        }
    }

    private void Count(Outgoing item, int sign)
    {
        if (item.Kind == OutgoingKind.Edit)
        {
            _edits += sign;
            _editBytes += sign * item.Size;
        }
        else
        {
            _others += sign;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // In
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Reads a message completely, on the thread of the connection.</summary>
    /// <exception cref="InvalidDataException">It is not one.</exception>
    public void Receive(byte[] bytes)
    {
        var message = Message.Read(bytes);
        switch (message)
        {
            case Ping:
                return;
            case EditRequest edit:
                edit.Edits = LevelParts.Decode(edit.Objects, isStrict, out var problem);
                edit.Problem = problem ?? (edit.Objects.Length > Limits.ObjectsPerEdit ? "Too many objects at once." : null);
                break;
            case Edited edited:
                edited.Edits = Trusted(edited.Objects);
                break;
            case SnapshotPart part:
                part.Edits = Trusted(part.Objects);
                break;
        }

        lock (_gate)
        {
            _incoming.Enqueue((message, bytes.Length));
            _incomingBytes += bytes.Length;
        }

        List<ObjectEdit> Trusted(WireObject[] objects)
        {
            var edits = LevelParts.Decode(objects, isStrict, out var problem);
            return problem == null ? edits : throw new InvalidDataException(problem);
        }
    }

    public bool TryRead(out Message message)
    {
        lock (_gate)
        {
            var found = _incoming.TryDequeue(out var next);
            message = next.Message;
            _incomingBytes -= next.Size;
            return found;
        }
    }

    private enum OutgoingKind
    {
        Answer,
        Edit,
        People,
        Holds,
        Look
    }

    private sealed record Outgoing(OutgoingKind Kind, int Size, Func<IEnumerable<byte[]>> Parts);
}

/// <summary>Writes a level as a row of messages.</summary>
internal static class Snapshots
{
    public static IEnumerable<byte[]> Write(RegistrySnapshot snapshot, long sequence, long answered)
    {
        var components = snapshot.Components.ToLookup(record => record.EntityId);
        var objects = new List<WireObject>();
        var size = 0;
        foreach (var id in snapshot.Entities)
        {
            var parts = new Dictionary<string, WirePart>();
            foreach (var record in components[id])
            {
                foreach (var (name, value) in LevelParts.Expand(record.TypeName, record.Value))
                {
                    var text = LevelParts.TextOf(value);
                    parts.TryAdd(name, new WirePart(null, new RawText(text)));
                    size += text.Length + name.Length;
                }
            }

            objects.Add(new WireObject(id, parts, true));
            if (size > Limits.SnapshotPartBytes)
            {
                yield return new SnapshotPart([.. objects], false, 0, 0).ToBytes();
                objects.Clear();
                size = 0;
            }
        }

        yield return new SnapshotPart([.. objects], true, sequence, answered).ToBytes();
    }
}
