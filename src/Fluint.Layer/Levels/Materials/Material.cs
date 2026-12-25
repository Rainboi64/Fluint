//
// Material.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     A material as it is in its file. It never changes: after a change there is another one, so ask <see cref="IMaterials" />
///     each time instead of keeping it.
/// </summary>
public sealed class Material
{
    private readonly Entity _entity;
    private readonly Registry _registry;

    /// <param name="name">See <see cref="Name" />.</param>
    /// <param name="parts">See <see cref="Parts" />.</param>
    /// <param name="problems">See <see cref="Problems" />.</param>
    /// <param name="registry">Holds the parts that loaded modules know, as components.</param>
    /// <param name="entity">The material in there.</param>
    public Material(string name, PropertyMap parts, IReadOnlyList<string> problems, Registry registry, Entity entity)
    {
        (Name, Parts, Problems, _registry, _entity) = (name, parts, problems, registry, entity);
        Surface = TryGet<MaterialSurface>(out var surface) ? surface : new MaterialSurface(null);
    }

    /// <summary>As faces use it, for example <c>wood</c>.</summary>
    public string Name
    {
        get;
    }

    /// <summary>Its file. A material that is only a script has none for its values, but a change makes one.</summary>
    public string Path => IsOnlyScript ? MaterialFiles.ScriptFor(Name) : MaterialFiles.PathFor(Name);

    /// <summary>
    ///     The script that calculates what it looks like, or null: the one that <see cref="Surface" /> names, or else the one beside it
    ///     with the same name, <c>materials/wood.script</c>. See <see cref="IMaterialScripts" />.
    /// </summary>
    public string? Script
    {
        get => string.IsNullOrEmpty(Surface.Script) ? field : Surface.Script;
        init;
    }

    /// <summary>Whether there is a script with its name, but no file with values.</summary>
    public bool IsOnlyScript
    {
        get;
        init;
    }

    /// <summary>Every part as JSON, by name, also those that no loaded module knows.</summary>
    public PropertyMap Parts
    {
        get;
    }

    /// <summary>What is wrong, in sentences. A part with a mistake is not used; the others are.</summary>
    public IReadOnlyList<string> Problems
    {
        get;
    }

    /// <summary>Whether the whole file could not be read. Then it looks as if it was not there, and cannot be changed by commands.</summary>
    public bool IsDamaged
    {
        get;
        init;
    }

    /// <summary>What it looks like; the defaults when the file does not say.</summary>
    public MaterialSurface Surface
    {
        get;
    }

    /// <summary>A part, when the material has it. That a file says nothing about fire is not the same as that it does not burn.</summary>
    public bool TryGet<T>(out T part) where T : struct
    {
        return _registry.TryGet(_entity, out part);
    }
}
