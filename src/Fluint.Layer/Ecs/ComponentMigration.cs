//
// ComponentMigration.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Fluint.Layer.DependencyInjection;

namespace Fluint.Layer.Ecs;

/// <summary>
///     Moves the components a module defines from the old version of their struct to the new one, in every
///     registry of the process. Types are matched by stable name (<see cref="ComponentAttribute" />).
/// </summary>
/// <remarks>
///     It runs on the main thread, in two steps. <see cref="Begin" /> does the work and can be undone with
///     <see cref="Rollback" />; <see cref="Commit" /> finishes it. No change records are produced, because the
///     content of the document stays the same.
/// </remarks>
internal sealed class ComponentMigration
{
    private readonly List<ComponentTypeInfo> _added = [];
    private readonly List<ComponentTypeInfo> _removed = [];
    private readonly Dictionary<Type, Type> _replacements = [];
    private readonly AssemblyLoadContext? _retiring;
    private readonly ComponentSerializer _serializer = new();
    private readonly List<Action> _undo = [];

    private ComponentMigration(AssemblyLoadContext? retiring)
    {
        _retiring = retiring;
    }

    /// <summary>How many values were moved.</summary>
    public int Moved
    {
        get;
        private set;
    }

    /// <summary>What was lost, in words.</summary>
    public List<string> Warnings
    {
        get;
    } = [];

    /// <param name="retiring">The context of the version that is going away, if any.</param>
    /// <param name="next">The new version, if any.</param>
    /// <exception cref="ModuleException">A value cannot be moved. Everything is as it was before.</exception>
    public static ComponentMigration Begin(AssemblyLoadContext? retiring, Assembly? next)
    {
        var migration = new ComponentMigration(retiring);

        try
        {
            migration.Run(next);
            return migration;
        }
        catch
        {
            migration.Rollback();
            throw;
        }
    }

    /// <summary>Converts a change that mentions an old type. Other changes are returned as they are.</summary>
    public Change Convert(in Change change)
    {
        return IsOld(change.OldValue) || IsOld(change.NewValue) ? change.With(ConvertValue) : change;
    }

    public void Commit()
    {
        foreach (var registry in Registry.All())
        {
            if (_replacements.Count > 0)
            {
                registry.MigrateRecorders(this);
            }
        }

        foreach (var info in _removed)
        {
            ComponentTypes.ReleaseId(info);
        }

        _undo.Clear();
    }

    public void Rollback()
    {
        for (var i = _undo.Count - 1; i >= 0; i--)
        {
            _undo[i]();
        }

        _undo.Clear();
    }

    private void Run(Assembly? next)
    {
        foreach (var info in ComponentTypes.Find(type => Retired.IsFrom(type, _retiring)))
        {
            ComponentTypes.Remove(info);
            _removed.Add(info);
            _undo.Add(() => ComponentTypes.PutBack(info));
        }

        if (next is not null)
        {
            _undo.Add(() =>
            {
                // Also finds types that a constructor of the failed version touched.
                foreach (var info in ComponentTypes.Find(type => type.Assembly == next))
                {
                    foreach (var registry in Registry.All())
                    {
                        if (registry.PoolOf(info) is { } pool)
                        {
                            registry.ReplacePool(info, pool, null, null);
                        }
                    }

                    ComponentTypes.Remove(info);
                    ComponentTypes.ReleaseId(info);
                }
            });

            try
            {
                ComponentTypes.RegisterAssembly(next);
            }
            catch (InvalidOperationException exception)
            {
                throw new ModuleException(exception.Message, exception);
            }

            _added.AddRange(ComponentTypes.Find(type => type.Assembly == next));
        }

        foreach (var old in _removed)
        {
            var replacement = old.Name is null ? null : _added.FirstOrDefault(info => info.Name == old.Name);

            if (replacement is not null)
            {
                _replacements.Add(old.Type, replacement.Type);
            }

            foreach (var registry in Registry.All())
            {
                if (registry.PoolOf(old) is { } pool)
                {
                    Move(registry, old, pool, replacement);
                }
            }
        }
    }

    private void Move(Registry registry, ComponentTypeInfo oldInfo, Pool old, ComponentTypeInfo? newInfo)
    {
        if (old.IsLocked)
        {
            throw new ModuleException($"A loop over {old.ComponentType.Name} is running, so it cannot be replaced now.");
        }

        if (registry.IsDerived)
        {
            // Its owner sees that ComponentTypes.Version changed and reads everything again, also after a rollback.
            registry.ReplacePool(oldInfo, old, null, null);
            return;
        }

        if (newInfo is null)
        {
            if (old is { Name: not null, Count: > 0 })
            {
                throw new ModuleException(
                    $"{old.Count} entities have a '{old.Name}' component, which the new version does not define. " +
                    "Swapping would delete that part of the document. Keep the component, or remove it from the " +
                    "entities first.");
            }

            if (old.Count > 0)
            {
                Warnings.Add($"{old.Count} {old.ComponentType.Name} component(s) were dropped: the struct has no " +
                             "[Component] name, so it cannot be matched with the new version's");
            }

            var position = registry.ReplacePool(oldInfo, old, null, null);
            _undo.Add(() => registry.InsertPool(oldInfo, old, position));
            return;
        }

        var values = new object[old.Count];

        for (var i = 0; i < values.Length; i++)
        {
            try
            {
                values[i] = _serializer.Convert(old.GetBoxed(i), newInfo.Type);
            }
            catch (Exception exception) when (exception is not ModuleException)
            {
                throw new ModuleException(
                    $"A '{old.Name}' component cannot be moved to the new version: " +
                    $"{exception.GetBaseException().Message}.", exception);
            }
        }

        var pool = newInfo.CreateDetachedPool(registry);
        pool.Fill(old.Entities, values);
        registry.ReplacePool(oldInfo, old, newInfo, pool);
        _undo.Add(() => registry.ReplacePool(newInfo, pool, oldInfo, old));
        Moved += values.Length;
    }

    private bool IsOld(object? value)
    {
        return value is not null && _replacements.ContainsKey(value.GetType());
    }

    private object ConvertValue(object value)
    {
        return IsOld(value) ? _serializer.Convert(value, _replacements[value.GetType()]) : value;
    }
}
