//
// ModuleCollection.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;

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
///         The order in which the classes were registered does not matter, so the result does not depend on the
///         order DLLs happen to be found on disk.
///     </para>
///     <para>This type is not thread-safe. Build it on one thread; the packet it produces is thread-safe.</para>
/// </remarks>
public class ModuleCollection
{
    private readonly Dictionary<Type, List<ModuleRegistration>> _candidates = [];
    private readonly List<Type> _instanced = [];

    /// <summary>The registration that won for each transient or singleton interface.</summary>
    public IReadOnlyList<ModuleRegistration> Registrations
    {
        get
        {
            return _candidates.Values.Select(candidates => Rank(candidates)[0]).ToList();
        }
    }

    /// <summary>The instanced module classes, in the order they were added. They are created in this order.</summary>
    public IReadOnlyList<Type> Instanced => _instanced;

    /// <summary>
    ///     One entry for every interface that has more than one registered implementation. Empty when there is
    ///     nothing ambiguous.
    /// </summary>
    public IReadOnlyList<ModuleConflict> Conflicts
    {
        get
        {
            return _candidates
                .Where(pair => pair.Value.Count > 1)
                .Select(pair =>
                {
                    var ranked = Rank(pair.Value);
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
        return new ModulePacket(runtime, Registrations, _instanced);
    }

    /// <summary>
    ///     Registers a module class by reading its module interface and that interface's
    ///     <see cref="InitializationAttribute" />. This is what the DLL scan does for every class it finds.
    /// </summary>
    /// <returns><c>false</c> if the class implements no module interface, so there was nothing to register.</returns>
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

    /// <summary>The deterministic duplicate rule described on the class. The winner is first.</summary>
    private static List<ModuleRegistration> Rank(IEnumerable<ModuleRegistration> candidates)
    {
        return candidates
            .OrderBy(registration => registration.Implementation.IsVisible ? 0 : 1)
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
