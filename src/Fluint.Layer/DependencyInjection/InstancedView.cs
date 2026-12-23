//
// InstancedView.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Something worked out from the list of instanced modules (jobs sorted by schedule, commands by name) that
///     follows module swaps. Get one from <see cref="ModulePacket.ViewInstances{T}" /> instead of keeping the
///     result of <c>GetInstances()</c> in a field.
/// </summary>
/// <remarks>
///     It is a cache. A swap empties it at once, so it never keeps the old module in memory, and the next read
///     of <see cref="Value" /> works it out again. A read that hits the cache compares one number.
/// </remarks>
public sealed class InstancedView<T> : IOwnedModule where T : class
{
    private readonly Func<IEnumerable<IModule>, T> _build;
    private readonly ModulePacket _packet;
    private Entry? _entry;

    internal InstancedView(ModulePacket packet, Func<IEnumerable<IModule>, T> build)
    {
        _packet = packet;
        _build = build;
    }

    /// <summary>The current value. Do not store it; read this property each time.</summary>
    public T Value
    {
        get
        {
            var version = _packet.Version;

            if (Volatile.Read(ref _entry) is { } entry && entry.Version == version)
            {
                return entry.Value;
            }

            var value = _build(_packet.GetInstances());

            // In the middle of a swap the list may still be thrown away, so it is not kept.
            if (!ModulePacket.IsSwapping)
            {
                Volatile.Write(ref _entry, new Entry(version, value));
            }

            return value;
        }
    }

    void IOwnedModule.DropIf(Func<Type, bool> isRetired)
    {
        Volatile.Write(ref _entry, null);
    }

    private sealed record Entry(int Version, T Value);
}
