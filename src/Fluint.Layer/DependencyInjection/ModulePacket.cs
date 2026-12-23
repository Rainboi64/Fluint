//
// ModulePacket.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     The dependency-injection container: it knows which class implements each module interface and builds
///     modules on request, filling in their constructor parameters.
/// </summary>
/// <remarks>
///     <para><b>Lifetimes</b> (see <see cref="InitializationMethod" />):</para>
///     <list type="bullet">
///         <item>
///             <b>Transient</b> (<see cref="CreateTransient{T}" />): a new object every time. The caller owns it.
///         </item>
///         <item>
///             <b>Singleton</b> (<see cref="GetSingleton{T}" />): one object per packet, built on first request
///             (lazily). The packet owns it.
///         </item>
///         <item>
///             <b>Instanced</b> (<see cref="GetInstances()" />): every instanced class is built once, all
///             together, the first time the list is asked for. The packet owns them.
///         </item>
///     </list>
///     <para>
///         <b>Host instances.</b> An object the host registered with
///         <see cref="ModuleCollection.AddInstance(Type, object)" /> is handed out as it is, to constructor
///         parameters and to <see cref="Resolve{T}" />. The packet did not create it, so the packet never
///         disposes it.
///     </para>
///     <para>
///         <b>Order does not matter.</b> Nothing is built when the packet is created, so a singleton may depend
///         on any other singleton no matter which DLL was scanned first. If two modules need each other in a
///         circle, the packet throws a <see cref="ModuleException" /> that names the whole chain instead of
///         recursing until the stack overflows.
///     </para>
///     <para>
///         <b>Threads.</b> Every member is safe to call from several threads. Singletons and instanced modules
///         are built under one lock, so two threads that ask at the same moment get the same object and its
///         constructor runs once. Transients are built without the lock. One thing to avoid: a singleton
///         constructor that blocks waiting for another thread which is itself asking the packet for a singleton
///         that does not exist yet. That is a deadlock.
///     </para>
///     <para>
///         <b>Swapping.</b> A module can be replaced while the packet is in use (see <c>ModuleSwapper</c>).
///         For a singleton of a live-swappable module, <see cref="GetSingleton{T}" /> therefore hands out a
///         forwarding object that stays valid across swaps; modules inside the same DLL get the real object.
///         <see cref="GetInstances()" /> returns a new list after a swap: do not keep the old one, or compare
///         <see cref="Version" />. For a transient, use <see cref="Own{T}" />.
///     </para>
///     <para>
///         <b>Disposal.</b> Whoever creates an object disposes it. <see cref="Dispose" /> disposes every
///         <see cref="IDisposable" /> singleton and instanced module, newest first, because the packet built
///         them. Transients belong to the caller that asked for them, and host instances to the host.
///     </para>
/// </remarks>
public sealed partial class ModulePacket : IDisposable
{
    /// <summary>
    ///     How many modules may be under construction inside one another on one thread. Real chains are a
    ///     handful of levels deep; reaching this means a circular dependency that goes through code the packet
    ///     cannot see (a constructor body that calls back into the packet).
    /// </summary>
    public const int MaxResolutionDepth = 100;

    // What this thread is building right now, outermost first. Each thread has its own list, so two threads
    // resolving at once never see each other's chain. Entries remember which packet they belong to, because a
    // thread can be inside two packets at the same time.
    [ThreadStatic] private static List<Frame> _resolutionStack;

    private readonly Lock _gate = new();

    // Objects the host built and registered. Never modified after the constructor, never disposed here.
    private readonly Dictionary<Type, object> _hostInstances;

    // Everything the packet built and owns, in the order construction finished. Guarded by _gate.
    private readonly List<object> _owned = [];

    // Reads are lock-free; writes only happen under _gate.
    private readonly ConcurrentDictionary<Type, Singleton> _singletons = new();

    private bool _creatingInstances;
    private volatile bool _disposed;
    private volatile IModule[] _instances;

    // Replaced as a whole by a swap.
    private volatile ModuleTable _table;

    internal ModulePacket(IRuntime runtime, IEnumerable<ModuleRegistration> registrations,
        IEnumerable<Type> instancedTypes, IReadOnlyDictionary<Type, object> hostInstances)
    {
        CurrentRuntime = runtime;

        // A copy: registering more instances on the collection later does not change a packet that exists.
        _hostInstances = new Dictionary<Type, object>(hostInstances);

        _table = new ModuleTable(1, registrations, instancedTypes);
        SingletonMappings = new SingletonView(this);
    }

    public IRuntime CurrentRuntime
    {
        get;
    }

    /// <summary>Every transient and singleton registration this packet can resolve.</summary>
    public IReadOnlyCollection<ModuleRegistration> Registrations => Table.Registrations.Values.ToArray();

    /// <summary>
    ///     Transient interface → implementing class. Read-only. The name is historical: see
    ///     <see cref="InitializationMethod.Scoped" />.
    /// </summary>
    public IReadOnlyDictionary<Type, Type> ScopedMappings =>
        new ReadOnlyDictionary<Type, Type>(Table.Registrations.Values
            .Where(registration => registration.Lifetime == InitializationMethod.Transient)
            .ToDictionary(registration => registration.Abstraction, registration => registration.Implementation));

    /// <summary>
    ///     Singleton interface → the singleton. Read-only. Because singletons are lazy, reading a value builds
    ///     that singleton if nobody asked for it before; listing <c>Keys</c> builds nothing.
    /// </summary>
    public IReadOnlyDictionary<Type, IModule> SingletonMappings
    {
        get;
    }

    /// <summary>
    ///     Disposes every <see cref="IDisposable" /> singleton and instanced module this packet built, in
    ///     reverse creation order. A module is always finished after the modules its constructor asked for,
    ///     so going backwards disposes a module before the things it depends on.
    /// </summary>
    /// <remarks>
    ///     Only what the packet created. Transients belong to their callers, and instances the host registered
    ///     with <see cref="ModuleCollection.AddInstance(Type, object)" /> belong to the host, which disposes
    ///     them after this.
    /// </remarks>
    /// <exception cref="AggregateException">
    ///     One or more modules threw from <c>Dispose</c>. The rest were still disposed.
    /// </exception>
    public void Dispose()
    {
        object[] owned;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owned = _owned.ToArray();
            _owned.Clear();
        }

        List<Exception> failures = null;

        for (var index = owned.Length - 1; index >= 0; index--)
        {
            if (owned[index] is not IDisposable disposable)
            {
                continue;
            }

            try
            {
                disposable.Dispose();
            }
            catch (Exception exception)
            {
                failures ??= [];
                failures.Add(new ModuleException(
                    $"{TypeNames.Describe(owned[index].GetType())} threw while being disposed: {exception.Message}",
                    exception));
            }
        }

        if (failures is not null)
        {
            throw new AggregateException(
                "Some modules failed to dispose. Every other module was still disposed.", failures);
        }
    }

    /// <summary>
    ///     Resolves <paramref name="type" /> whatever its lifetime is: an instance the host registered, a
    ///     registered module interface (transient or singleton), <see cref="ModulePacket" /> itself,
    ///     <c>IEnumerable&lt;IModule&gt;</c> (the instanced modules), or any concrete class, which is built on
    ///     the spot with its constructor parameters filled in.
    /// </summary>
    /// <exception cref="ModuleException">Nothing implements <paramref name="type" />, or building it failed.</exception>
    public object Resolve(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Resolve(type, null);
    }

    /// <inheritdoc cref="Resolve(Type)" />
    public T Resolve<T>()
    {
        return (T)Resolve(typeof(T), null);
    }

    /// <summary>The older name of <see cref="Resolve(Type)" />.</summary>
    public object FetchAndCreateInstance(Type type)
    {
        return Resolve(type);
    }

    /// <summary>
    ///     Builds a concrete class that is not registered as a module (a UI control, a window puppet), filling
    ///     in its constructor parameters from the packet. That is a new object every time, owned by the caller.
    ///     Given a module interface instead, it behaves like <see cref="Resolve{T}" />.
    /// </summary>
    public T CreateInstance<T>()
    {
        return (T)Resolve(typeof(T), null);
    }

    /// <summary>Builds a new object for a transient module interface. The caller owns it.</summary>
    /// <exception cref="ModuleException">
    ///     Nothing implements <typeparamref name="T" />, or it is registered as a singleton.
    /// </exception>
    public T CreateTransient<T>() where T : IModule
    {
        var type = typeof(T);

        if (_hostInstances.TryGetValue(type, out var hosted))
        {
            ThrowIfDisposed();
            throw new ModuleException(
                $"CreateTransient<{type.Name}>() was called, but the host registered an instance " +
                $"({TypeNames.Describe(hosted.GetType())}) for {TypeNames.Describe(type)}, so there is exactly " +
                "one and a new one cannot be created. Call Resolve to get it.");
        }

        var registration = RequireRegistration(type, InitializationMethod.Transient, $"CreateTransient<{type.Name}>()");
        return (T)Track(Construct(Close(registration, type), type, null, false), null);
    }

    /// <summary>
    ///     The old name of <see cref="CreateTransient{T}" />. Despite the name it has always returned a new
    ///     object on every call.
    /// </summary>
    public T CreateScoped<T>() where T : IModule
    {
        return CreateTransient<T>();
    }

    /// <summary>
    ///     Returns the one shared object for a singleton module interface, building it on the first call. If the
    ///     host registered an instance for the interface, that instance is returned.
    /// </summary>
    /// <exception cref="ModuleException">
    ///     Nothing implements <typeparamref name="T" />, it is registered as transient, or it depends on itself.
    /// </exception>
    public T GetSingleton<T>() where T : IModule
    {
        var type = typeof(T);

        if (_hostInstances.TryGetValue(type, out var hosted))
        {
            ThrowIfDisposed();
            return (T)hosted;
        }

        // The usual case first, before any work that only an error message needs.
        if (!Stage.IsOpenHere && _singletons.TryGetValue(type, out var existing))
        {
            ThrowIfDisposed();
            return (T)View(existing);
        }

        RequireRegistration(type, InitializationMethod.Singleton, $"GetSingleton<{type.Name}>()");
        return (T)GetOrCreateSingleton(type, null);
    }

    /// <summary>
    ///     Every instanced module (jobs, commands, tools, ...). They are all built by the first call and the same
    ///     objects are returned from then on, until a swap replaces the ones of one module.
    /// </summary>
    public IEnumerable<IModule> GetInstances()
    {
        ThrowIfDisposed();

        if (Stage.Of(this) is { } stage)
        {
            return stage.GetInstances();
        }

        // Fast path: a list never changes once it exists (a swap makes another one), so no lock is needed.
        var instances = _instances;
        if (instances is not null)
        {
            return instances;
        }

        using (EnterGateOutsideSwap())
        {
            if (_instances is not null)
            {
                return _instances;
            }

            ThrowIfDisposed();

            if (_creatingInstances)
            {
                throw new ModuleException(
                    "The instanced modules were requested while they were still being created" +
                    $"{DescribeChainSuffix()}. The constructor of an instanced module (or of something it " +
                    "creates) cannot ask for the full list of instanced modules, because the list is not " +
                    "complete yet. Ask for the list later, from a method instead of the constructor.");
            }

            _creatingInstances = true;
            var types = _table.Instanced;
            var created = new List<IModule>(types.Count);

            try
            {
                foreach (var type in types)
                {
                    created.Add((IModule)Construct(type, type, null, false));
                }
            }
            catch
            {
                // Half a list would mean some modules get created twice on the next attempt. Undo instead.
                DisposeQuietly(created);
                throw;
            }
            finally
            {
                _creatingInstances = false;
            }

            _owned.AddRange(created);
            _instances = created.ToArray();
            return _instances;
        }
    }

    /// <summary>The instanced modules that are a <typeparamref name="T" />.</summary>
    public IEnumerable<T> GetInstances<T>()
    {
        return GetInstances().OfType<T>();
    }

    /// <summary>
    ///     Whether <paramref name="type" /> is a registered transient or singleton module interface, or a type
    ///     the host registered an instance for. A closed generic such as <c>IRepository&lt;Mesh&gt;</c> counts
    ///     when <c>IRepository&lt;&gt;</c> is registered.
    /// </summary>
    public bool IsRegistered(Type type)
    {
        return type is not null && (_hostInstances.ContainsKey(type) || Table.TryGet(type, out _));
    }

    private object Resolve(Type type, ParameterInfo requestedBy)
    {
        ThrowIfDisposed();

        if (type == typeof(ModulePacket))
        {
            return this;
        }

        if (type == typeof(IEnumerable<IModule>))
        {
            return GetInstances();
        }

        // Before the modules: an instance the host registered on purpose beats a module found by scanning.
        if (_hostInstances.TryGetValue(type, out var hosted))
        {
            return hosted;
        }

        if (Table.TryGet(type, out var registration))
        {
            return registration.Lifetime == InitializationMethod.Singleton
                ? GetOrCreateSingleton(type, requestedBy)
                : Track(Construct(Close(registration, type), type, requestedBy, false), requestedBy);
        }

        if (IsConstructible(type))
        {
            return Track(Construct(type, type, requestedBy, false), requestedBy);
        }

        throw CannotSupply(type, requestedBy);
    }

    private object GetOrCreateSingleton(Type requested, ParameterInfo requestedBy)
    {
        if (Stage.Of(this) is { } stage)
        {
            return View(stage.GetOrCreateSingleton(requested, requestedBy));
        }

        // Fast path, no lock: the singleton already exists.
        if (_singletons.TryGetValue(requested, out var existing))
        {
            return View(existing);
        }

        // Slow path: build it. Only one thread at a time gets past this line, and it checks again, because
        // another thread may have built the singleton while this one was waiting for the lock. (This is
        // called double-checked locking.) The lock can be taken again by the thread that already holds it,
        // which is what lets a singleton's constructor ask for other singletons.
        using (EnterGateOutsideSwap())
        {
            if (_singletons.TryGetValue(requested, out existing))
            {
                return View(existing);
            }

            ThrowIfDisposed();

            // Looked up here, not by the caller: a swap may have changed the answer while this thread waited.
            if (!_table.TryGet(requested, out var registration))
            {
                throw CannotSupply(requested, requestedBy);
            }

            var instance = Construct(Close(registration, requested), requested, requestedBy, true);
            var singleton = new Singleton(instance, SlotFor(requested, instance));

            singleton.Slot?.Attach(instance);
            _singletons[requested] = singleton;
            _owned.Add(instance);
            return View(singleton);
        }
    }

    /// <summary>
    ///     Builds <paramref name="implementation" />: picks a constructor, resolves each parameter (which may
    ///     build more modules, recursively) and calls it. While that happens the type sits on this thread's
    ///     resolution stack, which is how circles are noticed.
    /// </summary>
    private object Construct(Type implementation, Type requestedAs, ParameterInfo requestedBy, bool singleton)
    {
        var stack = _resolutionStack ??= [];
        var frame = new Frame(this, implementation, requestedAs, requestedBy, singleton);

        ThrowIfCircular(stack, frame);
        stack.Add(frame);

        try
        {
            // GetOrAdd stores nothing when SelectConstructor throws, so a class that cannot be built is
            // examined (and explained) again on the next attempt.
            var (constructor, parameters) = Table.Plans.GetOrAdd(implementation, SelectConstructor);
            var arguments = new object[parameters.Length];

            for (var index = 0; index < parameters.Length; index++)
            {
                var parameter = parameters[index];

                arguments[index] = !CanSupply(parameter.ParameterType) && parameter.HasDefaultValue
                    ? parameter.DefaultValue
                    : Resolve(parameter.ParameterType, parameter);
            }

            try
            {
                return constructor.Invoke(arguments);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is ModuleException inner)
            {
                // A module further down the chain already explained what went wrong. Pass it on unchanged.
                ExceptionDispatchInfo.Capture(inner).Throw();
                throw;
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                var inner = exception.InnerException;
                throw new ModuleException(
                    $"The constructor of {TypeNames.Describe(implementation)} threw {inner.GetType().Name}: " +
                    $"{inner.Message}{DescribeChainSuffix()}.",
                    inner);
            }
        }
        finally
        {
            stack.RemoveAt(stack.Count - 1);
        }
    }

    private void ThrowIfCircular(List<Frame> stack, Frame next)
    {
        var depth = 0;
        var sameSingleton = false;
        var previous = -1;

        for (var index = 0; index < stack.Count; index++)
        {
            var frame = stack[index];

            if (!ReferenceEquals(frame.Owner, this))
            {
                continue;
            }

            depth++;
            sameSingleton |= next.Singleton && frame.Singleton && frame.RequestedAs == next.RequestedAs;

            if (frame.Implementation == next.Implementation)
            {
                previous = index;
            }
        }

        // Certain circle, case 1: a singleton asked for again while its own constructor is still running.
        // It cannot be handed out before it is finished, so there is no way to continue.
        var circular = sameSingleton;

        // Certain circle, case 2: the same class is already being built further up the chain, and every step
        // from there to here was a constructor parameter. Parameters are resolved the same way every time, so
        // this would repeat forever. If a step was an explicit call from inside a constructor body, the code
        // may have a condition that stops it; that is allowed, and the depth limit below catches it if it
        // never stops.
        if (!circular && previous >= 0 && next.RequestedBy is not null)
        {
            circular = true;

            for (var index = previous + 1; index < stack.Count && circular; index++)
            {
                circular = ReferenceEquals(stack[index].Owner, this) && stack[index].RequestedBy is not null;
            }
        }

        if (circular)
        {
            throw new ModuleException(
                $"Circular dependency: {DescribeChain(stack, next)}. " +
                $"{TypeNames.Describe(next.Implementation)} is still being constructed and was asked for " +
                "again before it finished. Break the circle by letting one of these modules take a " +
                "ModulePacket in its constructor and ask for the other one later, when it first needs it.");
        }

        if (depth >= MaxResolutionDepth)
        {
            throw new ModuleException(
                $"Probable circular dependency: {depth} modules are being constructed inside one another, " +
                $"which is more than the limit of {MaxResolutionDepth}. Chain: {DescribeChain(stack, next)}. " +
                "Look for the part of the chain that repeats.");
        }
    }

    /// <summary>
    ///     Picks the constructor to call. One public constructor: that one. Several: the one with the most
    ///     parameters among those whose parameters the packet can all supply ("greediest constructor"). A tie
    ///     is an error rather than a guess.
    /// </summary>
    private ConstructionPlan SelectConstructor(Type implementation)
    {
        var constructors = implementation.GetConstructors();

        if (constructors.Length == 1)
        {
            return new ConstructionPlan(constructors[0], constructors[0].GetParameters());
        }

        if (constructors.Length == 0)
        {
            throw new ModuleException(
                $"{TypeNames.Describe(implementation)} has no public constructor, so the module loader cannot " +
                $"create it{DescribeChainSuffix()}. Add a public constructor, or create this type yourself " +
                "instead of asking the loader for it.");
        }

        var usable = constructors
            .Where(constructor => constructor.GetParameters()
                .All(parameter => CanSupply(parameter.ParameterType) || parameter.HasDefaultValue))
            .ToList();

        if (usable.Count == 0)
        {
            throw new ModuleException(
                $"{TypeNames.Describe(implementation)} has {constructors.Length} public constructors and the " +
                $"module loader cannot supply the parameters of any of them{DescribeChainSuffix()}: " +
                $"{string.Join("; ", constructors.Select(DescribeConstructor))}. A constructor parameter must " +
                "be a module interface that some module implements, a type the host registered an instance for, " +
                "a ModulePacket, an IEnumerable<IModule> or a concrete class.");
        }

        var most = usable.Max(constructor => constructor.GetParameters().Length);
        var greediest = usable.Where(constructor => constructor.GetParameters().Length == most).ToList();

        if (greediest.Count > 1)
        {
            throw new ModuleException(
                $"{TypeNames.Describe(implementation)} has {greediest.Count} public constructors the module " +
                $"loader could use, each with {most} parameter(s){DescribeChainSuffix()}: " +
                $"{string.Join("; ", greediest.Select(DescribeConstructor))}. It will not guess. Keep one " +
                "public constructor for the loader and make the others internal or static factory methods.");
        }

        return new ConstructionPlan(greediest[0], greediest[0].GetParameters());
    }

    private ModuleRegistration RequireRegistration(Type type, InitializationMethod expected, string call)
    {
        ThrowIfDisposed();

        if (!Table.TryGet(type, out var registration))
        {
            throw CannotSupply(type, null);
        }

        if (registration.Lifetime == expected)
        {
            return registration;
        }

        throw new ModuleException(
            expected == InitializationMethod.Singleton
                ? $"{call} was called, but {TypeNames.Describe(type)} is a transient module " +
                  $"(implemented by {TypeNames.Describe(registration.Implementation)}), so there is no single " +
                  "shared object to return. Call CreateTransient to get a new one, or mark the interface " +
                  "[Initialization(InitializationMethod.Singleton)] if there should only be one."
                : $"{call} was called, but {TypeNames.Describe(type)} is a singleton module " +
                  $"(implemented by {TypeNames.Describe(registration.Implementation)}), so a second one must " +
                  "not be created. Call GetSingleton to get the shared object.");
    }

    /// <summary>Turns an open implementation (<c>Repository&lt;&gt;</c>) into the closed one that was asked for.</summary>
    private static Type Close(ModuleRegistration registration, Type requested)
    {
        var implementation = registration.Implementation;

        if (!implementation.IsGenericTypeDefinition)
        {
            return implementation;
        }

        if (requested.ContainsGenericParameters)
        {
            throw new ModuleException(
                $"{TypeNames.Describe(requested)} is an open generic type. Ask for it with its type arguments " +
                $"filled in (for example {TypeNames.Describe(requested).Replace("<>", "<SomeType>")}).");
        }

        try
        {
            return implementation.MakeGenericType(requested.GetGenericArguments());
        }
        catch (ArgumentException exception)
        {
            throw new ModuleException(
                $"{TypeNames.Describe(implementation)} cannot be used for {TypeNames.Describe(requested)}: " +
                $"the type arguments do not satisfy its constraints. {exception.Message}",
                exception);
        }
    }

    private bool CanSupply(Type type)
    {
        return type == typeof(ModulePacket)
               || type == typeof(IEnumerable<IModule>)
               || _hostInstances.ContainsKey(type)
               || Table.TryGet(type, out _)
               || IsConstructible(type);
    }

    private static bool IsConstructible(Type type)
    {
        return type.IsClass
               && !type.IsAbstract
               && !type.ContainsGenericParameters
               && !type.IsArray
               && !type.IsByRef
               && !type.IsPointer
               && type != typeof(string)
               && !typeof(Delegate).IsAssignableFrom(type);
    }

    private ModuleException CannotSupply(Type type, ParameterInfo requestedBy)
    {
        var requester = requestedBy is null
            ? ""
            : $" It is needed by parameter '{requestedBy.Name}' of the constructor of " +
              $"{TypeNames.Describe(requestedBy.Member.DeclaringType)}.";

        var chain = DescribeChainSuffix();
        if (chain.Length > 0)
        {
            chain = $" It was reached{chain}.";
        }

        if ((type.IsInterface || type.IsAbstract) && !typeof(IModule).IsAssignableFrom(type))
        {
            // Not a module interface, so no DLL scan will ever find an implementation. Only the host can
            // provide it.
            return new ModuleException(
                $"Nothing can supply {TypeNames.Describe(type)}.{requester}{chain} It is not a module interface " +
                "(it does not derive from IModule), so it has to be a host service: the host must register an " +
                "instance for it with ModuleCollection.AddInstance before the packet is generated.");
        }

        if (type.IsInterface || type.IsAbstract)
        {
            return new ModuleException(
                $"No module implements {TypeNames.Describe(type)}.{requester}{chain} Check that the DLL that " +
                "implements it is in the modules folder, and that neither the DLL nor the class is disabled in the " +
                "application database. Starting with --safe-mode ignores those choices.");
        }

        return new ModuleException(
            $"The module loader cannot supply a value of type {TypeNames.Describe(type)}.{requester}{chain} " +
            "It can only supply module interfaces, instances registered by the host, ModulePacket, " +
            "IEnumerable<IModule> and concrete classes.");
    }

    /// <summary>" while resolving A -> B -> C" for this thread's current chain, or "" when nothing is being built.</summary>
    private string DescribeChainSuffix()
    {
        var stack = _resolutionStack;

        return stack is null || !stack.Any(frame => ReferenceEquals(frame.Owner, this))
            ? ""
            : $" while resolving {DescribeChain(stack, null)}";
    }

    private string DescribeChain(List<Frame> stack, Frame next)
    {
        var frames = stack.Where(frame => ReferenceEquals(frame.Owner, this)).ToList();

        if (next is not null)
        {
            frames.Add(next);
        }

        const int head = 4;
        const int tail = 12;

        var builder = new StringBuilder();

        for (var index = 0; index < frames.Count; index++)
        {
            // A runaway chain can be a hundred entries long. Keep both ends, where the cause and the repeat are.
            if (frames.Count > head + tail && index == head)
            {
                builder.Append($" -> ... ({frames.Count - head - tail} more) ...");
                index = frames.Count - tail - 1;
                continue;
            }

            if (index > 0)
            {
                builder.Append(" -> ");
            }

            builder.Append(frames[index].Describe());
        }

        return builder.ToString();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static void DisposeQuietly(List<IModule> modules)
    {
        for (var index = modules.Count - 1; index >= 0; index--)
        {
            try
            {
                (modules[index] as IDisposable)?.Dispose();
            }
            catch
            {
                // Already unwinding from the failure that matters; a second error here would only hide it.
            }
        }
    }

    private static string DescribeConstructor(ConstructorInfo constructor)
    {
        var parameters = constructor.GetParameters()
            .Select(parameter => $"{TypeNames.Describe(parameter.ParameterType)} {parameter.Name}");

        return $"({string.Join(", ", parameters)})";
    }

    internal sealed record ConstructionPlan(ConstructorInfo Constructor, ParameterInfo[] Parameters);

    /// <summary>One module under construction on the current thread.</summary>
    private sealed record Frame(
        ModulePacket Owner,
        Type Implementation,
        Type RequestedAs,
        ParameterInfo RequestedBy,
        bool Singleton)
    {
        public string Describe()
        {
            return RequestedAs == Implementation
                ? TypeNames.Describe(Implementation)
                : $"{TypeNames.Describe(RequestedAs)} ({TypeNames.Describe(Implementation)})";
        }
    }

    /// <summary>
    ///     A read-only dictionary over the singletons that builds a singleton when its value is read. It exists
    ///     so code written against the old, eagerly filled dictionary keeps working.
    /// </summary>
    private sealed class SingletonView : IReadOnlyDictionary<Type, IModule>
    {
        private readonly ModulePacket _packet;

        public SingletonView(ModulePacket packet)
        {
            _packet = packet;
        }

        public int Count => Keys.Count();

        public IEnumerable<Type> Keys => _packet.Table.Registrations.Values
            .Where(registration => registration.Lifetime == InitializationMethod.Singleton
                                   && !registration.Abstraction.IsGenericTypeDefinition)
            .Select(registration => registration.Abstraction)
            .ToArray();

        public IEnumerable<IModule> Values => Keys.Select(key => this[key]);

        public IModule this[Type key]
        {
            get
            {
                if (!TryGetValue(key, out var value))
                {
                    throw new KeyNotFoundException($"{TypeNames.Describe(key)} is not a registered singleton module.");
                }

                return value;
            }
        }

        public bool ContainsKey(Type key)
        {
            return key is not null
                   && _packet.Table.TryGet(key, out var registration)
                   && registration.Lifetime == InitializationMethod.Singleton
                   && !key.ContainsGenericParameters;
        }

        public bool TryGetValue(Type key, out IModule value)
        {
            if (!ContainsKey(key))
            {
                value = null;
                return false;
            }

            value = (IModule)_packet.GetOrCreateSingleton(key, null);
            return true;
        }

        public IEnumerator<KeyValuePair<Type, IModule>> GetEnumerator()
        {
            return Keys.Select(key => new KeyValuePair<Type, IModule>(key, this[key])).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
