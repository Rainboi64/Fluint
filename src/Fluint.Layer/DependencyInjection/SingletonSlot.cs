//
// SingletonSlot.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     The fixed place behind a singleton that can be swapped. Consumers hold a generated forwarding object (see
///     <see cref="SingletonProxies" />) that asks this slot, on every call, which object is current.
/// </summary>
/// <remarks>Infrastructure: public only because generated code has to call it.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class SingletonSlot
{
    // How long a call may wait for a swap to finish before it gives up, and how long a swap waits for calls
    // that are already running.
    private static readonly TimeSpan CallerPatience = TimeSpan.FromSeconds(10);

    private readonly List<(EventInfo Event, Delegate Handler)> _handlers = [];
    private readonly Type _abstraction;

    // Null while the slot is paused, and when the module that implemented it was removed.
    private volatile Target? _current;
    private volatile int _pausedBy;
    private Target? _previous;
    private Target? _next;
    private Func<Delegate, bool>? _isRetired;

    internal SingletonSlot(Type abstraction)
    {
        _abstraction = abstraction;
        Proxy = SingletonProxies.Create(abstraction, this);
    }

    /// <summary>The object consumers hold. It never changes.</summary>
    internal object Proxy
    {
        get;
    }

    internal bool IsEmpty => _current is null && _pausedBy == 0;

    /// <summary>
    ///     Called by generated code before every forwarded call. The caller must call <see cref="Target.Exit" />
    ///     afterwards. Counting the calls is what lets a swap wait until nobody is inside the old object.
    /// </summary>
    public Target Enter()
    {
        while (true)
        {
            if (_current is not { } target)
            {
                if (EnterSlow() is not { } own)
                {
                    continue;
                }

                Interlocked.Increment(ref own.Calls);
                return own;
            }

            Interlocked.Increment(ref target.Calls);

            // Look again: a swap may have paused the slot between reading and counting. The increment is a full
            // memory barrier, so either the swap sees this call or this call sees the swap.
            if (ReferenceEquals(_current, target))
            {
                return target;
            }

            target.Exit();
        }
    }

    /// <summary>Called by generated code after an event subscription was forwarded, while the call is still counted.</summary>
    public void Subscribed(string eventName, Type declaringType, Delegate? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_handlers)
        {
            _handlers.Add((declaringType.GetEvent(eventName)!, handler));
        }
    }

    /// <summary>The opposite of <see cref="Subscribed" />.</summary>
    public void Unsubscribed(string eventName, Type declaringType, Delegate? handler)
    {
        lock (_handlers)
        {
            var index = _handlers.FindLastIndex(entry =>
                entry.Event.Name == eventName && entry.Event.DeclaringType == declaringType &&
                entry.Handler.Equals(handler));

            if (index >= 0)
            {
                _handlers.RemoveAt(index);
            }
        }
    }

    internal void Attach(object instance)
    {
        _current = new Target(instance);
    }

    /// <summary>
    ///     Stops new calls. Other threads that call the singleton now wait; the calling thread still gets through,
    ///     because the swap itself may need the object.
    /// </summary>
    internal void Pause()
    {
        _previous = _current;
        _next = null;
        _pausedBy = Environment.CurrentManagedThreadId;
        _current = null;
        Interlocked.MemoryBarrier();
    }

    /// <summary>Waits for calls that were already running when the slot was paused.</summary>
    /// <returns>False when one was still running after <paramref name="patience" />.</returns>
    internal bool WaitUntilIdle(TimeSpan patience)
    {
        var started = Stopwatch.GetTimestamp();
        var spinner = new SpinWait();

        while (_previous is not null && Volatile.Read(ref _previous.Calls) != 0)
        {
            if (Stopwatch.GetElapsedTime(started) > patience)
            {
                return false;
            }

            spinner.SpinOnce();
        }

        return true;
    }

    /// <summary>
    ///     Prepares the new object: from here on the swapping thread reaches it, and it gets the event handlers of
    ///     the old one. Handlers that belong to the version that is going away are left out.
    /// </summary>
    internal void Prepare(object next, Func<Delegate, bool> isRetired)
    {
        foreach (var (subscription, handler) in Handlers().Where(entry => !isRetired(entry.Handler)))
        {
            subscription.AddEventHandler(next, handler);
        }

        _next = new Target(next);
        _isRetired = isRetired;
    }

    /// <summary>Opens the slot again with the prepared object, or empty when there is none. Cannot fail.</summary>
    internal void Commit(List<string> warnings)
    {
        var previous = _previous;
        var old = Handlers();

        lock (_handlers)
        {
            if (_isRetired is { } isRetired)
            {
                _handlers.RemoveAll(entry => isRetired(entry.Handler));
            }
            else
            {
                _handlers.Clear();

                if (old.Length > 0)
                {
                    warnings.Add($"{old.Length} event handler(s) on {TypeNames.Describe(_abstraction)} were dropped, " +
                                 "because nothing implements it any more");
                }
            }
        }

        _current = _next;
        Release();

        // The old object must not keep its subscribers alive, or raise events nobody expects any more.
        foreach (var (subscription, handler) in previous is null ? [] : old)
        {
            Unsubscribe(previous!.Instance, subscription, handler, warnings);
        }
    }

    /// <summary>Opens the slot again with the object it had before.</summary>
    internal void Abort()
    {
        if (_pausedBy == 0)
        {
            return;
        }

        _current = _previous;
        Release();
    }

    /// <summary>Drops the subscriptions a retired module made on this singleton.</summary>
    internal void RemoveHandlers(Func<Delegate, bool> isRetired, List<string> warnings)
    {
        foreach (var (subscription, handler) in Handlers().Where(entry => isRetired(entry.Handler)))
        {
            Unsubscribed(subscription.Name, subscription.DeclaringType!, handler);

            if (_current is { } target)
            {
                Unsubscribe(target.Instance, subscription, handler, warnings);
            }
        }
    }

    private void Release()
    {
        _previous = null;
        _next = null;
        _isRetired = null;
        _pausedBy = 0;
    }

    private (EventInfo Event, Delegate Handler)[] Handlers()
    {
        lock (_handlers)
        {
            return _handlers.ToArray();
        }
    }

    /// <summary>What a call does while there is no current object. Null means: look again.</summary>
    private Target? EnterSlow()
    {
        var started = Stopwatch.GetTimestamp();
        var spinner = new SpinWait();

        while (true)
        {
            var pausedBy = _pausedBy;

            if (_current is not null)
            {
                return null;
            }

            if (pausedBy == Environment.CurrentManagedThreadId && (_next ?? _previous) is { } own)
            {
                return own;
            }

            if (pausedBy == 0 && _current is null && _pausedBy == 0)
            {
                throw new ModuleException(
                    $"The module that implemented {TypeNames.Describe(_abstraction)} was removed while the program " +
                    "was running, and nothing replaced it.");
            }

            if (Stopwatch.GetElapsedTime(started) > CallerPatience)
            {
                throw new TimeoutException(
                    $"Waited {CallerPatience.TotalSeconds:0} seconds for {TypeNames.Describe(_abstraction)}, whose " +
                    "module is being swapped.");
            }

            spinner.SpinOnce();
        }
    }

    private static void Unsubscribe(object instance, EventInfo subscription, Delegate handler, List<string> warnings)
    {
        try
        {
            subscription.RemoveEventHandler(instance, handler);
        }
        catch (Exception exception)
        {
            warnings.Add($"removing a handler from {subscription.Name} failed: {exception.GetBaseException().Message}");
        }
    }

    /// <summary>One object that is or was behind the slot, with the number of calls running inside it.</summary>
    public sealed class Target
    {
        internal int Calls;

        internal Target(object instance)
        {
            Instance = instance;
        }

        public object Instance
        {
            get;
        }

        public void Exit()
        {
            Interlocked.Decrement(ref Calls);
        }
    }
}

/// <summary>Finds what belongs to a load context that is going away.</summary>
internal static class Retired
{
    /// <summary>Whether <paramref name="type" />, or one of its type arguments, was loaded into <paramref name="context" />.</summary>
    public static bool IsFrom(Type type, AssemblyLoadContext? context)
    {
        if (context is null || !type.IsCollectible)
        {
            return false;
        }

        if (type.HasElementType)
        {
            return IsFrom(type.GetElementType()!, context);
        }

        return AssemblyLoadContext.GetLoadContext(type.Assembly) == context
               || (type.IsGenericType && type.GetGenericArguments().Any(argument => IsFrom(argument, context)));
    }

    /// <summary>
    ///     Whether calling <paramref name="handler" /> would run code of <paramref name="context" />, or whether
    ///     holding it would keep an object of it alive.
    /// </summary>
    public static bool IsFrom(Delegate handler, AssemblyLoadContext? context)
    {
        return (handler.Target is { } target && IsFrom(target.GetType(), context))
               || (handler.Method.DeclaringType is { } declaring && IsFrom(declaring, context))
               || (handler.Method.IsGenericMethod &&
                   handler.Method.GetGenericArguments().Any(argument => IsFrom(argument, context)));
    }

    /// <summary>The handlers of a multicast delegate without those of <paramref name="context" />.</summary>
    public static T? Without<T>(T? handlers, AssemblyLoadContext context, ref int removed) where T : Delegate
    {
        if (handlers is null)
        {
            return null;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            if (IsFrom(handler, context))
            {
                handlers = (T?)Delegate.Remove(handlers, handler);
                removed++;
            }
        }

        return handlers;
    }
}
