//
// StableId.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;

namespace Fluint.Layer.Ecs;

/// <summary>
///     The identity of an entity outside one process: the name files and network messages use for it.
/// </summary>
/// <remarks>
///     <para>
///         It is a pair: the id of the peer (one editing session) that created the entity, and a counter that peer
///         increases for every entity it creates. Two peers can create entities at the same moment without asking
///         each other, because their peer halves differ. Unlike a random GUID, creating one is a single increment,
///         the ids of one session sort in creation order, and they are short when printed.
///     </para>
///     <para>
///         A peer id is drawn at random for every session (see <see cref="Registry(ulong)" />), so a counter never
///         has to be saved or restored: a new session cannot repeat an id an earlier session gave out.
///     </para>
/// </remarks>
public readonly struct StableId : IEquatable<StableId>, IComparable<StableId>
{
    public StableId(ulong peer, ulong sequence)
    {
        if (peer == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(peer), "Peer 0 is reserved for StableId.None.");
        }

        Peer = peer;
        Sequence = sequence;
    }

    /// <summary>The id of an entity that has none: a local entity that is never saved or shared.</summary>
    public static StableId None => default;

    /// <summary>The session that created the entity. Never zero for a real id.</summary>
    public ulong Peer
    {
        get;
    }

    /// <summary>The creating peer's counter value for this entity.</summary>
    public ulong Sequence
    {
        get;
    }

    public bool IsNone => Peer == 0;

    public bool Equals(StableId other)
    {
        return Peer == other.Peer && Sequence == other.Sequence;
    }

    public override bool Equals(object? obj)
    {
        return obj is StableId other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Peer, Sequence);
    }

    /// <summary>Orders by peer, then by sequence. Snapshots use this order so that saved output is repeatable.</summary>
    public int CompareTo(StableId other)
    {
        var byPeer = Peer.CompareTo(other.Peer);
        return byPeer != 0 ? byPeer : Sequence.CompareTo(other.Sequence);
    }

    public static bool operator ==(StableId left, StableId right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(StableId left, StableId right)
    {
        return !left.Equals(right);
    }

    /// <summary>Text form <c>peer-sequence</c> in lowercase hexadecimal, for example <c>9f3a61c2d4e5b701-2a</c>.</summary>
    public override string ToString()
    {
        return IsNone ? "none" : string.Create(CultureInfo.InvariantCulture, $"{Peer:x}-{Sequence:x}");
    }

    public static bool TryParse(ReadOnlySpan<char> text, out StableId id)
    {
        id = default;
        var dash = text.IndexOf('-');
        if (dash <= 0
            || !ulong.TryParse(text[..dash], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var peer)
            || !ulong.TryParse(text[(dash + 1)..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                out var sequence)
            || peer == 0)
        {
            return false;
        }

        id = new StableId(peer, sequence);
        return true;
    }

    public static StableId Parse(ReadOnlySpan<char> text)
    {
        return TryParse(text, out var id)
            ? id
            : throw new FormatException($"'{text}' is not a stable id. Expected 'peer-sequence' in hexadecimal.");
    }
}
