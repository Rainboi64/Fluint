//
// OwnedModule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Threading;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Holds one transient module and replaces it when its module is swapped. Get one from
///     <see cref="ModulePacket.Own{T}" /> instead of keeping the result of <c>CreateTransient</c> in a field.
/// </summary>
/// <remarks>
///     A transient belongs to whoever asked for it, so the container cannot replace it behind the owner's back.
///     This is an owner that can: on a swap it disposes the old object at once, and builds a new one the next time
///     <see cref="Value" /> is read. State in the old object is lost; keep it in the owner.
/// </remarks>
public sealed class OwnedModule<T> : IOwnedModule, IDisposable where T : IModule
{
    private readonly Lock _gate = new();
    private readonly ModulePacket _packet;
    private bool _disposed;
    private T? _value;

    internal OwnedModule(ModulePacket packet)
    {
        _packet = packet;
    }

    /// <summary>The current object. Do not store it; read this property each time.</summary>
    public T Value
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _value ??= _packet.CreateTransient<T>();
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Drop();
        }
    }

    void IOwnedModule.DropIf(Func<Type, bool> isRetired)
    {
        lock (_gate)
        {
            if (_value is not null && isRetired(_value.GetType()))
            {
                Drop();
            }
        }
    }

    private void Drop()
    {
        var value = _value;
        _value = default;
        (value as IDisposable)?.Dispose();
    }
}

internal interface IOwnedModule
{
    void DropIf(Func<Type, bool> isRetired);
}
