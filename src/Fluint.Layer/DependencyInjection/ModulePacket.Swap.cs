//
// ModulePacket.Swap.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Modularity;

namespace Fluint.Layer.DependencyInjection;

// The part of the packet that lets a module be replaced while the packet is in use.
//
// It works like a database transaction. BeginSwap opens a "stage": a second table and a second set of objects that
// only the swapping thread sees. Everything that can fail happens there. Then either Commit makes the stage the
// real thing by replacing a few references, which cannot fail, or Abort throws it away.
public sealed partial class ModulePacket
{
    // Which slot forwards to which singleton. A slot outlives the module behind it: consumers keep its proxy.
    private readonly ConcurrentDictionary<Type, SingletonSlot> _slots = new();

    // Transient objects of unloadable modules, without keeping them alive. They answer "who still holds the old
    // version?" and find the owners that must let go.
    private readonly List<(WeakReference Module, string RequestedBy)> _transients = [];
    private readonly List<WeakReference<IOwnedModule>> _owners = [];
    private int _transientsPruneAt = 64;

    private volatile Stage _stage;

    /// <summary>
    ///     Raised after a module was added, replaced or removed, on the thread that did the swap (the main
    ///     thread). Handlers of a module that is itself replaced are removed automatically.
    /// </summary>
    public event EventHandler<ModulesChangedEventArgs> ModulesChanged;

    /// <summary>
    ///     Goes up by one with every swap. Code that keeps something derived from <see cref="GetInstances()" />
    ///     compares this number and derives it again when it changed.
    /// </summary>
    public int Version => _table.Version;

    private ModuleTable Table => Stage.Of(this)?.Table ?? _table;

    /// <summary>
    ///     A holder for a transient module that builds a new object after the module was swapped. Dispose the
    ///     holder when you are done with it.
    /// </summary>
    public OwnedModule<T> Own<T>() where T : IModule
    {
        return Register(new OwnedModule<T>(this));
    }

    /// <summary>
    ///     Something worked out from the list of instanced modules, which is worked out again after a swap. See
    ///     <see cref="InstancedView{T}" />.
    /// </summary>
    public InstancedView<T> ViewInstances<T>(Func<IEnumerable<IModule>, T> build) where T : class
    {
        ArgumentNullException.ThrowIfNull(build);
        return Register(new InstancedView<T>(this, build));
    }

    /// <summary>Whether the current thread is in the middle of a swap.</summary>
    internal static bool IsSwapping => Stage.IsOpenHere;

    private T Register<T>(T owner) where T : IOwnedModule
    {
        lock (_owners)
        {
            _owners.RemoveAll(reference => !reference.TryGetTarget(out _));
            _owners.Add(new WeakReference<IOwnedModule>(owner));
        }

        return owner;
    }

    /// <summary>
    ///     Opens a stage for <paramref name="next" />, pauses the singletons that will change, and waits until no
    ///     call is running inside them.
    /// </summary>
    /// <param name="next">The registrations after the swap. The version number is filled in here.</param>
    /// <param name="retiring">The context of the version that is going away, or null when a module is added.</param>
    /// <param name="patience">How long to wait for running calls.</param>
    /// <exception cref="ModuleException">The swap is not possible. The packet is unchanged.</exception>
    internal Stage BeginSwap(ModuleCollection next, AssemblyLoadContext retiring, TimeSpan patience)
    {
        if (_resolutionStack is { Count: > 0 })
        {
            throw new ModuleException("A module cannot be swapped from inside a module's constructor.");
        }

        Stage stage;

        lock (_gate)
        {
            ThrowIfDisposed();
            stage = new Stage(this, new ModuleTable(_table.Version + 1, next.Registrations, next.Instanced), retiring);
            _stage = stage;
        }

        try
        {
            stage.Open(patience);
            return stage;
        }
        catch
        {
            stage.Abort();
            throw;
        }
    }

    /// <summary>
    ///     Takes the lock for building shared objects, once no swap is in progress. A swap does not hold the lock
    ///     while it waits for running calls, because one of those calls may need it.
    /// </summary>
    private Lock.Scope EnterGateOutsideSwap()
    {
        var spinner = new SpinWait();

        while (true)
        {
            var scope = _gate.EnterScope();

            if (_stage is null)
            {
                return scope;
            }

            scope.Dispose();
            spinner.SpinOnce();
        }
    }

    /// <summary>What a consumer gets for a singleton: the forwarding object, or the real one inside its own DLL.</summary>
    private object View(Singleton singleton)
    {
        if (singleton.Slot is null)
        {
            return singleton.Instance;
        }

        // Classes of one DLL are always replaced together, so between them the direct reference is safe. During
        // a swap it is also necessary: the new classes must see each other, not the old ones.
        return _resolutionStack is { Count: > 0 } stack
               && ReferenceEquals(stack[^1].Owner, this)
               && stack[^1].Implementation.Assembly == singleton.Instance.GetType().Assembly
            ? singleton.Instance
            : singleton.Slot.Proxy;
    }

    private SingletonSlot SlotFor(Type requested, object instance)
    {
        // A module in the default context can never be replaced, so its singletons need no detour. That is what
        // keeps the graphics device and other busy objects at full speed.
        return instance.GetType().IsCollectible && SingletonProxies.Supports(requested)
            ? _slots.GetOrAdd(requested, type => new SingletonSlot(type))
            : null;
    }

    private object Track(object module, ParameterInfo requestedBy)
    {
        if (!module.GetType().IsCollectible)
        {
            return module;
        }

        lock (_transients)
        {
            if (_transients.Count >= _transientsPruneAt)
            {
                _transients.RemoveAll(entry => !entry.Module.IsAlive);
                _transientsPruneAt = Math.Max(64, _transients.Count * 2);
            }

            _transients.Add((new WeakReference(module), requestedBy is null
                ? null
                : TypeNames.Describe(requestedBy.Member.DeclaringType)));
        }

        return module;
    }

    /// <summary>A singleton and, when it can be swapped, the slot that forwards to it.</summary>
    internal sealed record Singleton(object Instance, SingletonSlot Slot);

    /// <summary>One swap in progress in one packet.</summary>
    internal sealed class Stage
    {
        // The swapping thread sees the stage; every other thread still sees the packet as it was.
        [ThreadStatic] private static List<Stage> _open;

        private readonly List<object> _built = [];
        private readonly ModulePacket _packet;
        private readonly AssemblyLoadContext _retiring;
        private readonly Dictionary<Type, Singleton> _retiredSingletons = [];
        private readonly Dictionary<Type, Singleton> _singletons = [];
        private readonly List<SingletonSlot> _slots = [];
        private readonly Dictionary<string, (int Version, string State)> _states = [];
        private readonly List<IDisposable> _users = [];
        private readonly HashSet<Type> _wanted = [];
        private IModule[] _instances;
        private bool _creatingInstances;

        public Stage(ModulePacket packet, ModuleTable table, AssemblyLoadContext retiring)
        {
            _packet = packet;
            _retiring = retiring;
            Table = table;
            (_open ??= []).Add(this);
        }

        /// <summary>Whether this thread is swapping something right now, in any packet.</summary>
        public static bool IsOpenHere => _open is { Count: > 0 };

        public ModuleTable Table
        {
            get;
        }

        /// <summary>Whether the list of instanced modules is going to be different.</summary>
        public bool InstancedChanged => !Table.Instanced.SequenceEqual(_packet._table.Instanced);

        public static Stage Of(ModulePacket packet)
        {
            if (_open is null)
            {
                return null;
            }

            foreach (var stage in _open)
            {
                if (ReferenceEquals(stage._packet, packet))
                {
                    return stage;
                }
            }

            return null;
        }

        public void Open(TimeSpan patience)
        {
            foreach (var (requested, singleton) in _packet._singletons)
            {
                var answer = Table.TryGet(requested, out var registration)
                             && registration.Lifetime == InitializationMethod.Singleton
                    ? Close(registration, requested)
                    : null;

                if (answer == singleton.Instance.GetType())
                {
                    continue;
                }

                // Without a slot the real object was handed out. That is fine for an interface only its own
                // module can name, because those objects go away together.
                if (singleton.Slot is null && !Retired.IsFrom(requested, _retiring))
                {
                    throw new ModuleException(
                        $"{TypeNames.Describe(requested)} is already in use and other modules hold " +
                        $"{TypeNames.Describe(singleton.Instance.GetType())} directly, so it cannot be replaced " +
                        "while the program runs.");
                }

                _retiredSingletons.Add(requested, singleton);

                if (answer is not null)
                {
                    _wanted.Add(requested);
                }
            }

            // Somebody may still hold the proxy of a module that was removed earlier. Connect it again.
            foreach (var (requested, slot) in _packet._slots)
            {
                if (slot.IsEmpty && Table.TryGet(requested, out var registration)
                                 && registration.Lifetime == InitializationMethod.Singleton)
                {
                    _wanted.Add(requested);
                    _slots.Add(slot);
                }
            }

            _slots.AddRange(_retiredSingletons.Values.Select(singleton => singleton.Slot).OfType<SingletonSlot>());

            foreach (var slot in _slots)
            {
                slot.Pause();
            }

            foreach (var (requested, singleton) in _retiredSingletons)
            {
                if (singleton.Slot?.WaitUntilIdle(patience) == false)
                {
                    throw new ModuleException(
                        $"A call to {TypeNames.Describe(requested)} has been running for more than " +
                        $"{patience.TotalSeconds:0.#} seconds, so its module cannot be replaced now. Try again when " +
                        "it is idle.");
                }
            }

            // Last, because it interrupts running work, which is a pity if the swap was refused above anyway.
            var leaving = RetiredInstances().Concat(_retiredSingletons.Values.Select(singleton => singleton.Instance).OfType<IModule>()).Distinct().ToArray();

            foreach (var user in _packet._singletons.Values.Select(singleton => singleton.Instance).Distinct()
                         .OfType<IModuleUser>().ToArray())
            {
                _users.Add(user.StopUsing(leaving, patience));
            }
        }

        /// <summary>Asks the objects that are going away for their state.</summary>
        public void CaptureState()
        {
            var retired = _retiredSingletons
                .Select(entry => (Key: TypeNames.Describe(entry.Key), entry.Value.Instance))
                .Concat(RetiredInstances().Select(module => (TypeNames.Describe(module.GetType()), (object)module)));

            foreach (var (key, module) in retired)
            {
                if (module is IHandoverState source)
                {
                    _states[key] = (source.StateVersion, source.CaptureState());
                }
            }
        }

        /// <summary>Builds the replacements for everything that existed, and gives them the captured state.</summary>
        public void Build()
        {
            foreach (var requested in _wanted)
            {
                GetOrCreateSingleton(requested, null);
            }

            if (_packet._instances is not null)
            {
                GetInstances();
            }

            foreach (var (requested, singleton) in _singletons)
            {
                Restore(TypeNames.Describe(requested), singleton.Instance);
            }

            foreach (var module in (_instances ?? []).Where(module => _built.Contains(module)))
            {
                Restore(TypeNames.Describe(module.GetType()), module);
            }

            foreach (var singleton in _singletons.Values)
            {
                if (singleton.Slot is not null && _slots.Contains(singleton.Slot))
                {
                    singleton.Slot.Prepare(singleton.Instance, IsRetired);
                }
            }
        }

        public Singleton GetOrCreateSingleton(Type requested, ParameterInfo requestedBy)
        {
            if (_singletons.TryGetValue(requested, out var staged))
            {
                return staged;
            }

            if (_packet._singletons.TryGetValue(requested, out var existing) && !_retiredSingletons.ContainsKey(requested))
            {
                return existing;
            }

            if (!Table.TryGet(requested, out var registration))
            {
                throw _packet.CannotSupply(requested, requestedBy);
            }

            var instance = _packet.Construct(Close(registration, requested), requested, requestedBy, true);
            _built.Add(instance);

            var singleton = new Singleton(instance, _packet.SlotFor(requested, instance));

            // A slot nobody has used yet can be connected right away; only this thread can see it.
            if (singleton.Slot is { IsEmpty: true })
            {
                singleton.Slot.Attach(instance);
            }

            _singletons.Add(requested, singleton);
            return singleton;
        }

        public IModule[] GetInstances()
        {
            if (_instances is not null)
            {
                return _instances;
            }

            if (_creatingInstances)
            {
                throw new ModuleException(
                    "The instanced modules were requested while they were being replaced. The constructor of an " +
                    "instanced module cannot ask for the full list of instanced modules. Ask for it later, from a " +
                    "method instead of the constructor.");
            }

            _creatingInstances = true;

            // Modules that do not change keep their object; only the swapped DLL's classes are built again.
            var existing = (_packet._instances ?? []).ToDictionary(module => module.GetType());

            _instances = Table.Instanced.Select(type =>
            {
                if (existing.TryGetValue(type, out var module))
                {
                    return module;
                }

                module = (IModule)_packet.Construct(type, type, null, false);
                _built.Add(module);
                return module;
            }).ToArray();

            return _instances;
        }

        /// <summary>
        ///     Makes the stage real. Nothing in here can fail: it only replaces references. Returns the objects to
        ///     dispose, in order.
        /// </summary>
        public IReadOnlyList<object> Commit(List<string> warnings)
        {
            var retired = _retiredSingletons.Values.Select(singleton => singleton.Instance)
                .Concat(RetiredInstances())
                .ToHashSet(ReferenceEqualityComparer.Instance);

            lock (_packet._gate)
            {
                // Everybody who asks after this line gets the new version.
                foreach (var requested in _retiredSingletons.Keys)
                {
                    _packet._singletons.TryRemove(requested, out _);
                }

                foreach (var (requested, singleton) in _singletons)
                {
                    _packet._singletons[requested] = singleton;
                }

                _packet._table = Table;
                _packet._instances = _instances;
            }

            // Everybody who already holds a proxy gets the new version after this.
            foreach (var slot in _slots)
            {
                slot.Commit(warnings);
            }

            List<object> disposing;

            lock (_packet._gate)
            {
                disposing = _packet._owned.Where(retired.Contains).Reverse().ToList();
                _packet._owned.RemoveAll(retired.Contains);
                _packet._owned.AddRange(_built);
            }

            Close();
            return disposing;
        }

        public void Abort()
        {
            foreach (var slot in _slots)
            {
                slot.Abort();
            }

            foreach (var (requested, singleton) in _singletons)
            {
                // Slots that were created for this stage have nobody behind them again.
                if (singleton.Slot is not null && !_slots.Contains(singleton.Slot))
                {
                    _packet._slots.TryRemove(requested, out _);
                }
            }

            Close();
            DisposeQuietly(_built.OfType<IModule>().ToList());
        }

        private bool IsRetired(Delegate handler)
        {
            return Retired.IsFrom(handler, _retiring);
        }

        private IEnumerable<IModule> RetiredInstances()
        {
            return (_packet._instances ?? []).Where(module => !Table.Instanced.Contains(module.GetType()));
        }

        private void Restore(string key, object module)
        {
            if (module is IHandoverState target && _states.TryGetValue(key, out var captured))
            {
                target.RestoreState(captured.Version, captured.State);
            }
        }

        private void Close()
        {
            _open.Remove(this);
            _packet._stage = null;

            foreach (var user in _users)
            {
                user.Dispose();
            }

            _users.Clear();
        }

        private static Type Close(ModuleRegistration registration, Type requested)
        {
            return ModulePacket.Close(registration, requested);
        }
    }

    /// <summary>After a swap: lets go of everything in this packet that belongs to the old version.</summary>
    internal void ReleaseRetired(AssemblyLoadContext retired, IReadOnlyList<object> disposing, List<string> warnings)
    {
        lock (_owners)
        {
            foreach (var reference in _owners)
            {
                if (reference.TryGetTarget(out var owner))
                {
                    Attempt("disposing a transient module", warnings,
                        () => owner.DropIf(type => Retired.IsFrom(type, retired)));
                }
            }
        }

        foreach (var module in disposing.OfType<IDisposable>())
        {
            Attempt($"disposing {TypeNames.Describe(module.GetType())}", warnings, module.Dispose);
        }

        RemoveHandlers(retired, warnings);
    }

    /// <summary>Removes event handlers that belong to <paramref name="retired" /> from everything the packet knows.</summary>
    internal void RemoveHandlers(AssemblyLoadContext retired, List<string> warnings)
    {
        foreach (var slot in _slots.Values)
        {
            slot.RemoveHandlers(handler => Retired.IsFrom(handler, retired), warnings);
        }

        var removed = 0;
        ModulesChanged = Retired.Without(ModulesChanged, retired, ref removed);
    }

    internal void RaiseModulesChanged(ModulesChangedEventArgs arguments, List<string> warnings)
    {
        foreach (var handler in ModulesChanged?.GetInvocationList() ?? [])
        {
            Attempt($"the ModulesChanged handler of {TypeNames.Describe(handler.Method.DeclaringType)}", warnings,
                () => ((EventHandler<ModulesChangedEventArgs>)handler)(this, arguments));
        }
    }

    /// <summary>Describes transient objects of <paramref name="retired" /> that are still alive.</summary>
    internal IEnumerable<string> DescribeSurvivors(WeakReference retired)
    {
        (WeakReference Module, string RequestedBy)[] transients;

        lock (_transients)
        {
            transients = _transients.ToArray();
        }

        return transients
            .Where(entry => entry.Module.Target is { } module
                            && AssemblyLoadContext.GetLoadContext(module.GetType().Assembly) == retired.Target)
            .GroupBy(entry => (Type: TypeNames.Describe(entry.Module.Target?.GetType()), entry.RequestedBy))
            .Select(group => $"{group.Count()} transient object(s) of {group.Key.Type}, " +
                             (group.Key.RequestedBy is null
                                 ? "created by an explicit call and still referenced by the caller"
                                 : $"created for the constructor of {group.Key.RequestedBy}"));
    }

    private static void Attempt(string what, List<string> warnings, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            warnings.Add($"{what} failed: {exception.GetBaseException().Message}");
        }
    }
}
