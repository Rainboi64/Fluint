//
// ComponentTypes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace Fluint.Layer.Ecs;

/// <summary>
///     The process-wide catalogue of component types: which struct has which stable name.
/// </summary>
/// <remarks>
///     <para>
///         Every <see cref="Registry" /> in the process shares it, because CLR types are process-wide too. A name
///         reaches the catalogue in one of three ways: a <see cref="ComponentAttribute" /> on the struct, read the
///         first time any registry touches the type; <see cref="RegisterAssembly" />, which reads the attributes of
///         every struct in an assembly; or an explicit <see cref="Register{T}" /> call.
///     </para>
///     <para>
///         Going from a type to its name needs no setup. Going from a name back to a type (loading a file, applying
///         a change from another peer) only works for types the catalogue has already seen, so the module loader
///         must call <see cref="RegisterAssembly" /> for every module DLL it loads.
///     </para>
///     <para>
///         When a module is swapped, <see cref="ComponentMigration" /> removes its types from the catalogue. Until
///         then the catalogue keeps the module's DLL in memory, like any static collection of types would.
///     </para>
///     <para>This class is thread-safe. A registry is not.</para>
/// </remarks>
public static class ComponentTypes
{
    private static readonly object Gate = new();
    private static readonly Dictionary<Type, ComponentTypeInfo> ByType = [];
    private static readonly Dictionary<string, ComponentTypeInfo> ByName = new(StringComparer.Ordinal);

    // Ids of types that were removed. They are used again, because Registry._pools is as long as the highest id.
    private static readonly Stack<int> FreeIds = [];
    private static int _nextId;
    private static int _version;

    /// <summary>
    ///     Goes up whenever a stable name appears or goes away, so also when a module is replaced. Whoever turns names from
    ///     files into components compares it, and reads the files again.
    /// </summary>
    public static int Version => Volatile.Read(ref _version);

    /// <summary>The types whose stable name starts with <paramref name="prefix" />, by name. Do not keep them: a module can go.</summary>
    public static IReadOnlyList<(string Name, Type Type)> WithPrefix(string prefix)
    {
        lock (Gate)
        {
            return [.. ByName.Where(item => item.Key.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(item => item.Key, StringComparer.Ordinal)
                .Select(item => (item.Key, item.Value.Type))];
        }
    }

    /// <summary>Gives <typeparamref name="T" /> a stable name without using an attribute.</summary>
    public static void Register<T>(string name) where T : struct
    {
        Register(typeof(T), name);
    }

    /// <summary>
    ///     Gives a component struct a stable name. Call it at startup, before any registry stores the type.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     The name belongs to another type, the type already has a different name, or a registry already uses the
    ///     type as a runtime-only component (changing that now would leave earlier changes unrecorded).
    /// </exception>
    public static void Register(Type type, string name)
    {
        ArgumentNullException.ThrowIfNull(type);
        ValidateName(name);

        lock (Gate)
        {
            var info = GetInfoLocked(type);
            if (info.Name == name)
            {
                return;
            }

            if (info.Name != null)
            {
                throw new InvalidOperationException(
                    $"Component type {type} is already named '{info.Name}' and cannot also be named '{name}'.");
            }

            if (info.Used)
            {
                throw new InvalidOperationException(
                    $"Component type {type} is already stored in a registry as a runtime-only component. " +
                    "Register component names at startup, before the type is first used.");
            }

            BindNameLocked(info, name);
        }
    }

    /// <summary>
    ///     Reads the <see cref="ComponentAttribute" /> of every struct in <paramref name="assembly" />, so that
    ///     their names can be resolved when a file or a change record mentions them.
    /// </summary>
    /// <returns>How many named component types the assembly contains.</returns>
    public static int RegisterAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            // Some types could not be loaded (a missing optional dependency). Register the ones that could.
            types = exception.Types;
        }

        var count = 0;
        foreach (var type in types)
        {
            if (type is { IsValueType: true, IsEnum: false, IsGenericTypeDefinition: false }
                && type.IsDefined(typeof(ComponentAttribute), false))
            {
                GetInfo(type);
                count++;
            }
        }

        return count;
    }

    /// <summary>The stable name of a component type, or false when it is runtime-only.</summary>
    public static bool TryGetName(Type type, [NotNullWhen(true)] out string? name)
    {
        ArgumentNullException.ThrowIfNull(type);
        name = IsComponentType(type) ? GetInfo(type).Name : null;
        return name != null;
    }

    /// <summary>The component type registered under a stable name, or false when the catalogue has not seen it.</summary>
    public static bool TryGetType(string name, [NotNullWhen(true)] out Type? type)
    {
        type = TryGetInfo(name, out var info) ? info.Type : null;
        return type != null;
    }

    internal static bool TryGetInfo(string name, [NotNullWhen(true)] out ComponentTypeInfo? info)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (Gate)
        {
            return ByName.TryGetValue(name, out info);
        }
    }

    internal static ComponentTypeInfo GetInfo(Type type)
    {
        lock (Gate)
        {
            return GetInfoLocked(type);
        }
    }

    /// <summary>The catalogue entries whose type matches.</summary>
    internal static ComponentTypeInfo[] Find(Func<Type, bool> predicate)
    {
        lock (Gate)
        {
            return ByType.Values.Where(info => predicate(info.Type)).ToArray();
        }
    }

    /// <summary>Removes an entry. Its id stays reserved until <see cref="ReleaseId" />, so it can be put back.</summary>
    internal static void Remove(ComponentTypeInfo info)
    {
        lock (Gate)
        {
            ByType.Remove(info.Type);

            if (info.Name != null)
            {
                ByName.Remove(info.Name);
                _version++;
            }
        }
    }

    internal static void PutBack(ComponentTypeInfo info)
    {
        lock (Gate)
        {
            ByType.Add(info.Type, info);

            if (info.Name != null)
            {
                ByName.Add(info.Name, info);
                _version++;
            }
        }
    }

    internal static void ReleaseId(ComponentTypeInfo info)
    {
        lock (Gate)
        {
            FreeIds.Push(info.Id);
        }
    }

    private static ComponentTypeInfo GetInfoLocked(Type type)
    {
        if (ByType.TryGetValue(type, out var info))
        {
            return info;
        }

        if (!IsComponentType(type))
        {
            throw new ArgumentException($"{type} cannot be a component: components are non-generic-definition structs.",
                nameof(type));
        }

        var declaredName = type.GetCustomAttribute<ComponentAttribute>(false)?.Name;
        if (declaredName != null)
        {
            ValidateName(declaredName);
        }

        // The dense id indexes Registry._pools, so looking up a pool is an array read, not a dictionary lookup.
        info = new ComponentTypeInfo(type, FreeIds.TryPop(out var free) ? free : _nextId++);
        if (declaredName != null)
        {
            BindNameLocked(info, declaredName);
        }

        ByType.Add(type, info);
        return info;
    }

    private static void BindNameLocked(ComponentTypeInfo info, string name)
    {
        if (ByName.TryGetValue(name, out var owner))
        {
            throw new InvalidOperationException(
                $"Component name '{name}' is already used by {owner.Type} ({owner.Type.Assembly.GetName().Name}) " +
                $"and cannot also name {info.Type} ({info.Type.Assembly.GetName().Name}). " +
                "Names must be unique across all loaded modules.");
        }

        ByName.Add(name, info);
        info.Name = name;
        _version++;
    }

    private static bool IsComponentType(Type type)
    {
        return type is { IsValueType: true, IsEnum: false, IsGenericTypeDefinition: false, IsByRefLike: false }
               && Nullable.GetUnderlyingType(type) == null;
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A component name cannot be empty.", nameof(name));
        }
    }
}

/// <summary>What the catalogue knows about one component type.</summary>
internal sealed class ComponentTypeInfo
{
    private Func<Registry, Pool>? _poolFactory;

    internal ComponentTypeInfo(Type type, int id)
    {
        Type = type;
        Id = id;
    }

    public Type Type
    {
        get;
    }

    /// <summary>A small dense number for the type, unique in this process. Never saved.</summary>
    public int Id
    {
        get;
    }

    /// <summary>The stable name, or null for a runtime-only component.</summary>
    public string? Name
    {
        get;
        internal set;
    }

    /// <summary>True once any registry has created a pool for the type. After that its name is frozen.</summary>
    public bool Used
    {
        get;
        internal set;
    }

    /// <summary>
    ///     Creates the pool for a type that is only known as a <see cref="System.Type" />, which is the case when a
    ///     file or change record names a component that the calling code never mentions in source.
    /// </summary>
    public Pool CreatePool(Registry registry)
    {
        _poolFactory ??= (Func<Registry, Pool>)typeof(ComponentTypeInfo)
            .GetMethod(nameof(CreateTypedPool), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(Type)
            .CreateDelegate(typeof(Func<Registry, Pool>));
        return _poolFactory(registry);
    }

    /// <summary>Creates a pool that is not part of the registry yet.</summary>
    public Pool CreateDetachedPool(Registry registry)
    {
        return (Pool)Activator.CreateInstance(typeof(Pool<>).MakeGenericType(Type),
            BindingFlags.NonPublic | BindingFlags.Instance, null, [registry, this], null)!;
    }

    private static Pool CreateTypedPool<T>(Registry registry) where T : struct
    {
        return registry.Pool<T>();
    }
}

/// <summary>
///     Per-type constants. The CLR creates one copy of a generic static class per type argument, so reading
///     <c>ComponentType&lt;Position&gt;.Id</c> costs a field read and no lookup.
/// </summary>
internal static class ComponentType<T> where T : struct
{
    public static readonly ComponentTypeInfo Info = ComponentTypes.GetInfo(typeof(T));
    public static readonly int Id = Info.Id;
}
