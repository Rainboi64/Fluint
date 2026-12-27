//
// ModuleCollection.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     The list of registrations ("interface X is implemented by class Y, with lifetime Z") that a
///     <see cref="ModulePacket" /> is built from. Fill it first, then call <see cref="GenerateModulePacket" />.
/// </summary>
/// <remarks>
///     <para>
///         Registering never creates a module. Objects are only built later, by the packet, when something asks
///         for them.
///     </para>
///     <para>
///         <b>Duplicates.</b> A transient or singleton interface can only be answered by one class. If several
///         are registered for it, none of them is thrown away silently: the collection keeps all candidates,
///         uses the first one in this fixed order, and reports the rest in <see cref="Conflicts" />:
///     </para>
///     <list type="number">
///         <item>public classes before non-public ones (a public class is one its author meant others to use);</item>
///         <item>then alphabetical by full type name (ordinal);</item>
///         <item>then alphabetical by assembly name.</item>
///     </list>
///     <para>
///         <see cref="Prefer" /> overrides that order for one interface. A duplicate that was settled this way
///         is a decision, not a conflict, so it is not reported.
///     </para>
///     <para>
///         The order in which the classes were registered does not matter, so the result does not depend on the
///         order DLLs happen to be found on disk.
///     </para>
///     <para>
///         <b>Host instances.</b> <see cref="AddInstance(Type, object)" /> registers an object the host already
///         built (a database it opened before any module was loaded). It is the one registration that is not a
///         module: its type needs no <see cref="IModule" /> and no <see cref="InitializationAttribute" />. If a
///         scanned module implements the same type, the host's instance wins and the module is reported in
///         <see cref="Conflicts" />: something a person registered on purpose beats something a scan found.
///     </para>
///     <para>This type is not thread-safe. Build it on one thread; the packet it produces is thread-safe.</para>
/// </remarks>
public class ModuleCollection
{
    private readonly Dictionary<Type, List<ModuleRegistration>> _candidates = [];
    private readonly Dictionary<Type, object> _hostInstances = [];
    private readonly List<Type> _instanced = [];

    // Interface -> the class somebody chose for it. Both are full type names.
    private readonly Dictionary<string, string> _preferred = new(StringComparer.Ordinal);

    /// <summary>
    ///     The registration that won for each transient or singleton interface. An interface that is answered
    ///     by a host instance (see <see cref="HostInstances" />) is not listed: no module is built for it.
    /// </summary>
    public IReadOnlyList<ModuleRegistration> Registrations
    {
        get
        {
            return _candidates
                .Where(pair => !_hostInstances.ContainsKey(pair.Key))
                .Select(pair => Rank(pair.Key, pair.Value)[0])
                .ToList();
        }
    }

    /// <summary>The objects registered with <see cref="AddInstance(Type, object)" />, by the type they answer.</summary>
    public IReadOnlyDictionary<Type, object> HostInstances => _hostInstances;

    /// <summary>The instanced module classes, in the order they were added. They are created in this order.</summary>
    public IReadOnlyList<Type> Instanced => _instanced;

    /// <summary>
    ///     One entry for every type that has more than one candidate: several module classes for one interface,
    ///     or module classes for a type the host registered an instance for. Empty when there is nothing
    ///     ambiguous.
    /// </summary>
    public IReadOnlyList<ModuleConflict> Conflicts
    {
        get
        {
            return _candidates
                .Where(pair => (pair.Value.Count > 1 && !IsSettled(pair.Key, pair.Value))
                               || _hostInstances.ContainsKey(pair.Key))
                .Select(pair =>
                {
                    var ranked = Rank(pair.Key, pair.Value);

                    // The host's instance beats every module, so all of them are on the losing side.
                    if (_hostInstances.TryGetValue(pair.Key, out var instance))
                    {
                        return new ModuleConflict(
                            pair.Key,
                            instance.GetType(),
                            ranked.Select(registration => registration.Implementation).ToList(),
                            true);
                    }

                    return new ModuleConflict(
                        pair.Key,
                        ranked[0].Implementation,
                        ranked.Skip(1).Select(registration => registration.Implementation).ToList());
                })
                .OrderBy(conflict => TypeNames.Describe(conflict.Abstraction), StringComparer.Ordinal)
                .ToList();
        }
    }

    /// <summary>
    ///     Builds the container. Each call returns a separate packet with its own singletons and instanced
    ///     modules. Nothing is created yet: see <see cref="ModulePacket" />.
    /// </summary>
    public ModulePacket GenerateModulePacket(IRuntime runtime)
    {
        return new ModulePacket(runtime, Registrations, _instanced, _hostInstances);
    }

    /// <summary>
    ///     Registers an object that already exists, so modules can receive it as a constructor parameter or
    ///     through <see cref="ModulePacket.Resolve{T}" />. Meant for services the host creates before the
    ///     modules are loaded, such as a database it has already opened.
    /// </summary>
    /// <param name="abstraction">
    ///     The type other code asks for, usually an interface. It does not have to derive from
    ///     <see cref="IModule" /> or carry <see cref="InitializationAttribute" />: it is a host service, not a
    ///     module that the scan discovers.
    /// </param>
    /// <param name="instance">The object to hand out. Every request for <paramref name="abstraction" /> gets this exact object.</param>
    /// <remarks>
    ///     <para>
    ///         <b>Ownership.</b> Whoever creates an object disposes it. The container did not create this one,
    ///         so <see cref="ModulePacket.Dispose" /> never disposes it; the host does, after it has killed the
    ///         runtimes that use it.
    ///     </para>
    ///     <para>
    ///         <b>Sharing.</b> Every packet generated from this collection hands out the same object, so it is
    ///         shared by all runtimes (unlike a singleton module, which is one per packet). Make it thread-safe
    ///         if modules use it from several threads.
    ///     </para>
    ///     <para>
    ///         <b>Conflict with a module.</b> If a module class implements <paramref name="abstraction" /> as a
    ///         transient or singleton, the instance wins, no matter whether it was registered before or after
    ///         the module, and <see cref="Conflicts" /> names both. Instanced modules are not affected: they
    ///         are found by type, not by this key, and are still created.
    ///     </para>
    ///     <para>
    ///         Registering the same object for the same type again does nothing. Registering a different object
    ///         for a type that already has one is an error: it would not be clear which one modules get.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="abstraction" /> or <paramref name="instance" /> is null.</exception>
    /// <exception cref="ArgumentException">
    ///     The instance is not an <paramref name="abstraction" />, the type cannot be a key (an open generic, a
    ///     value type, or a type the packet answers itself), or another instance is already registered for it.
    /// </exception>
    public void AddInstance(Type abstraction, object instance)
    {
        ArgumentNullException.ThrowIfNull(abstraction);
        ArgumentNullException.ThrowIfNull(instance);

        if (abstraction.ContainsGenericParameters)
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(abstraction)} is an open generic type. An instance has one definite type, " +
                "so register it under a closed type such as IRepository<Mesh>.",
                nameof(abstraction));
        }

        if (abstraction.IsValueType)
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(abstraction)} is a value type. Every request would get its own copy, not " +
                "the same object, so it cannot be registered as an instance.",
                nameof(abstraction));
        }

        if (abstraction == typeof(ModulePacket) || abstraction == typeof(IEnumerable<IModule>))
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(abstraction)} is answered by the packet itself and cannot be replaced by " +
                "an instance.",
                nameof(abstraction));
        }

        if (!abstraction.IsInstanceOfType(instance))
        {
            throw new ArgumentException(
                $"The instance is a {TypeNames.Describe(instance.GetType())}, which is not a " +
                $"{TypeNames.Describe(abstraction)}, so it cannot be registered under that type.",
                nameof(instance));
        }

        if (_hostInstances.TryGetValue(abstraction, out var existing) && !ReferenceEquals(existing, instance))
        {
            throw new ArgumentException(
                $"An instance ({TypeNames.Describe(existing.GetType())}) is already registered for " +
                $"{TypeNames.Describe(abstraction)}. Only one object can answer a type; register each type once.",
                nameof(abstraction));
        }

        _hostInstances[abstraction] = instance;
    }

    /// <inheritdoc cref="AddInstance(Type, object)" />
    /// <typeparam name="TAbstraction">
    ///     The type other code asks for. Write it out: <c>AddInstance&lt;IDatabase&gt;(database)</c>. If it is
    ///     left to the compiler, it becomes the class of the variable, and a module asking for the interface
    ///     would not find the instance.
    /// </typeparam>
    public void AddInstance<TAbstraction>(TAbstraction instance) where TAbstraction : class
    {
        AddInstance(typeof(TAbstraction), instance);
    }

    /// <summary>
    ///     Registers a module class by reading its module interface and that interface's
    ///     <see cref="InitializationAttribute" />. This is what the DLL scan does for every class it finds.
    /// </summary>
    /// <returns><c>false</c> if the class implements no module interface or is marked with <see cref="NotAModuleAttribute" />, so there was nothing to register.</returns>
    /// <exception cref="ModuleException">The class has several module interfaces and none is the obvious one.</exception>
    public bool AddModule(Type implementation)
    {
        ArgumentNullException.ThrowIfNull(implementation);

        if (!ModulesManager.TryGetParentModule(implementation, out var parent))
        {
            return false;
        }

        AddModule(parent, implementation, ModulesManager.GetLifetime(parent) ?? InitializationMethod.Transient);
        return true;
    }

    /// <summary>Registers <paramref name="implementation" /> under <paramref name="abstraction" /> with an explicit lifetime.</summary>
    public void AddModule(Type abstraction, Type implementation, InitializationMethod lifetime)
    {
        switch (lifetime)
        {
            case InitializationMethod.Transient:
                MapTransient(abstraction, implementation);
                break;
            case InitializationMethod.Singleton:
                MapSingleton(abstraction, implementation);
                break;
            case InitializationMethod.Instanced:
                AddInstanced(implementation);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(lifetime), lifetime,
                    "Unknown initialization method. Expected Transient (0), Singleton (1) or Instanced (2).");
        }
    }

    /// <summary>Every request for <paramref name="abstraction" /> builds a new <paramref name="implementation" />.</summary>
    public void MapTransient(Type abstraction, Type implementation)
    {
        Map(abstraction, implementation, InitializationMethod.Transient);
    }

    /// <summary>
    ///     The old name of <see cref="MapTransient(Type, Type)" />. It never created anything scoped: it has
    ///     always built a new object on every request.
    /// </summary>
    public void MapScoped(Type abstraction, Type implementation)
    {
        MapTransient(abstraction, implementation);
    }

    /// <summary>
    ///     The first request for <paramref name="abstraction" /> builds one <paramref name="implementation" />;
    ///     every later request gets that same object.
    /// </summary>
    public void MapSingleton(Type abstraction, Type implementation)
    {
        ArgumentNullException.ThrowIfNull(implementation);

        if (!typeof(IModule).IsAssignableFrom(implementation))
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(implementation)} does not implement {nameof(IModule)}, so it cannot be a singleton module.",
                nameof(implementation));
        }

        Map(abstraction, implementation, InitializationMethod.Singleton);
    }

    /// <summary>
    ///     Adds a class that is created once and handed out as part of
    ///     <see cref="ModulePacket.GetInstances()" />. Adding the same class twice has no effect.
    /// </summary>
    public void AddInstanced(Type instanced)
    {
        ArgumentNullException.ThrowIfNull(instanced);
        EnsureCreatable(instanced);

        if (instanced.ContainsGenericParameters)
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(instanced)} is an open generic class. An instanced module is created " +
                "without anyone naming its type arguments, so it cannot be generic.",
                nameof(instanced));
        }

        if (!typeof(IModule).IsAssignableFrom(instanced))
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(instanced)} does not implement {nameof(IModule)}, so it cannot be an instanced module.",
                nameof(instanced));
        }

        if (!_instanced.Contains(instanced))
        {
            _instanced.Add(instanced);
        }
    }

    public void MapTransient<TAbstraction, TImplementation>()
        where TAbstraction : IModule
        where TImplementation : IModule
    {
        MapTransient(typeof(TAbstraction), typeof(TImplementation));
    }

    /// <inheritdoc cref="MapScoped(Type, Type)" />
    public void MapScoped<TAbstraction, TImplementation>()
        where TAbstraction : IModule
        where TImplementation : IModule
    {
        MapTransient(typeof(TAbstraction), typeof(TImplementation));
    }

    public void MapSingleton<TAbstraction, TImplementation>()
        where TAbstraction : IModule
        where TImplementation : IModule
    {
        MapSingleton(typeof(TAbstraction), typeof(TImplementation));
    }

    public void AddInstanced<TInstancedType>()
    {
        AddInstanced(typeof(TInstancedType));
    }

    private void Map(Type abstraction, Type implementation, InitializationMethod lifetime)
    {
        ArgumentNullException.ThrowIfNull(abstraction);
        ArgumentNullException.ThrowIfNull(implementation);
        EnsureCreatable(implementation);
        EnsureImplements(abstraction, implementation);

        if (!_candidates.TryGetValue(abstraction, out var candidates))
        {
            candidates = [];
            _candidates[abstraction] = candidates;
        }

        var registration = new ModuleRegistration(abstraction, implementation, lifetime);

        // Registering the very same pair again changes nothing; it is not a conflict.
        if (!candidates.Contains(registration))
        {
            candidates.Add(registration);
        }
    }

    /// <summary>
    ///     Makes one class win for an interface, whatever the usual order says. Both are full type names, because
    ///     the choice is made before anything is loaded. If the class turns out not to be there, the usual order
    ///     applies.
    /// </summary>
    public void Prefer(string abstraction, string implementation)
    {
        _preferred[abstraction] = implementation;
    }

    /// <summary>
    ///     A copy without the classes of <paramref name="old" /> and with <paramref name="types" /> instead, for
    ///     swapping a module. New instanced classes take the place of the old ones in the creation order.
    /// </summary>
    internal ModuleCollection With(Assembly old, IEnumerable<Type> types)
    {
        var copy = new ModuleCollection();

        foreach (var (abstraction, instance) in _hostInstances)
        {
            copy._hostInstances.Add(abstraction, instance);
        }

        foreach (var (abstraction, implementation) in _preferred)
        {
            copy._preferred.Add(abstraction, implementation);
        }

        foreach (var (abstraction, candidates) in _candidates)
        {
            var remaining = candidates.Where(candidate => candidate.Implementation.Assembly != old).ToList();

            if (remaining.Count > 0)
            {
                copy._candidates.Add(abstraction, remaining);
            }
        }

        var position = _instanced.FindIndex(type => type.Assembly == old);
        copy._instanced.AddRange(_instanced.Where(type => type.Assembly != old));
        var before = copy._instanced.Count;

        foreach (var type in types)
        {
            copy.AddModule(type);
        }

        if (position >= 0)
        {
            var added = copy._instanced.GetRange(before, copy._instanced.Count - before);
            copy._instanced.RemoveRange(before, added.Count);
            copy._instanced.InsertRange(position, added);
        }

        return copy;
    }

    /// <summary>Choices that could not be honoured: the interface has implementations, but not the chosen one.</summary>
    internal IEnumerable<(string Abstraction, string Implementation)> UnmetPreferences()
    {
        return _candidates
            .Where(pair => _preferred.ContainsKey(TypeNames.Describe(pair.Key)) && !IsSettled(pair.Key, pair.Value))
            .Select(pair => (TypeNames.Describe(pair.Key), _preferred[TypeNames.Describe(pair.Key)]));
    }

    private bool IsSettled(Type abstraction, IEnumerable<ModuleRegistration> candidates)
    {
        return _preferred.TryGetValue(TypeNames.Describe(abstraction), out var preferred)
               && candidates.Any(candidate => TypeNames.Describe(candidate.Implementation) == preferred);
    }

    /// <summary>The deterministic duplicate rule described on the class. The winner is first.</summary>
    private List<ModuleRegistration> Rank(Type abstraction, IEnumerable<ModuleRegistration> candidates)
    {
        var preferred = _preferred.GetValueOrDefault(TypeNames.Describe(abstraction));

        return candidates
            .OrderBy(registration => TypeNames.Describe(registration.Implementation) == preferred ? 0 : 1)
            .ThenBy(registration => registration.Implementation.IsVisible ? 0 : 1)
            .ThenBy(registration => TypeNames.Describe(registration.Implementation), StringComparer.Ordinal)
            .ThenBy(registration => registration.Implementation.Assembly.FullName, StringComparer.Ordinal)
            .ThenBy(registration => (int)registration.Lifetime)
            .ToList();
    }

    private static void EnsureCreatable(Type implementation)
    {
        if (!implementation.IsClass || implementation.IsAbstract)
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(implementation)} cannot be registered as a module implementation: " +
                "it must be a class that is not abstract, because the loader has to create it with 'new'.",
                nameof(implementation));
        }
    }

    private static void EnsureImplements(Type abstraction, Type implementation)
    {
        if (implementation.IsGenericTypeDefinition)
        {
            // An open generic pair such as IRepository<> / Repository<>. The request supplies the type
            // arguments later, so both sides must take the same number of them.
            var matches = abstraction.IsGenericTypeDefinition
                          && abstraction.GetGenericArguments().Length == implementation.GetGenericArguments().Length
                          && implementation.GetInterfaces()
                              .Concat(BaseTypes(implementation))
                              .Any(type => type.IsGenericType && type.GetGenericTypeDefinition() == abstraction);

            if (!matches)
            {
                throw new ArgumentException(
                    $"{TypeNames.Describe(implementation)} is an open generic class, so it can only be registered " +
                    "under an open generic type it implements with the same number of type arguments " +
                    $"(for example IRepository<> for Repository<>). {TypeNames.Describe(abstraction)} is not one.",
                    nameof(implementation));
            }

            return;
        }

        if (abstraction.ContainsGenericParameters || !abstraction.IsAssignableFrom(implementation))
        {
            throw new ArgumentException(
                $"{TypeNames.Describe(implementation)} does not implement {TypeNames.Describe(abstraction)}, " +
                "so it cannot be registered as its implementation.",
                nameof(implementation));
        }
    }

    private static IEnumerable<Type> BaseTypes(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }
}
