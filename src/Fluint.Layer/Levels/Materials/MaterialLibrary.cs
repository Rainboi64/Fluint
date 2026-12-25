//
// MaterialLibrary.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Layer.Levels.Materials;

/// <summary>
///     The materials of the project as they were last read, and what was changed. Kept by the host and not in a module, so that
///     every module can be replaced; written by <see cref="IMaterials" /> only.
/// </summary>
public sealed class MaterialLibrary
{
    static MaterialLibrary()
    {
        ComponentTypes.RegisterAssembly(typeof(MaterialLibrary).Assembly);
    }

    /// <summary>Taken while anything here is written. Commands run on other threads when there is no window.</summary>
    public Lock Gate
    {
        get;
    } = new();

    /// <summary>One entity for each material, with its parts as components. The files have the truth, so this can be emptied any time.</summary>
    public Registry Registry
    {
        get;
    } = new() { IsDerived = true };

    /// <summary>By name.</summary>
    public ImmutableSortedDictionary<string, KnownMaterial> Entries
    {
        get;
        set;
    } = ImmutableSortedDictionary<string, KnownMaterial>.Empty;

    /// <summary>Why not all files were read, or null.</summary>
    public string? Problem
    {
        get;
        set;
    }

    /// <summary>See <see cref="IMaterials.Version" />.</summary>
    public long Version
    {
        get;
        set;
    }

    /// <summary>The revision of the project's files when they were last looked at.</summary>
    public long SeenProject
    {
        get;
        set;
    } = -1;

    /// <summary><see cref="ComponentTypes.Version" /> when the parts were last read.</summary>
    public int SeenTypes
    {
        get;
        set;
    } = -1;

    /// <summary>What can be taken back, the newest at the end.</summary>
    public List<MaterialStep> Steps
    {
        get;
    } = [];

    /// <summary>See <see cref="IMaterials.LastChange" />.</summary>
    public MaterialChange? LastChange
    {
        get;
        set;
    }
}

/// <param name="Material">What was read.</param>
/// <param name="File">The file as it was then, to see whether it has to be read again. Without a size for one that is only a script.</param>
/// <param name="ReadAt">When, in UTC.</param>
/// <param name="Fingerprint">Of its content.</param>
/// <param name="Entity">Its parts in <see cref="MaterialLibrary.Registry" />.</param>
/// <param name="Files">The files it refers to, such as its image, and whether they were there.</param>
/// <param name="Beside">The script with the same name, or null.</param>
public sealed record KnownMaterial(Material Material, FileEntry File, DateTime ReadAt, string Fingerprint, Entity Entity,
    IReadOnlyDictionary<string, bool> Files, string? Beside = null);

/// <summary>Files before and after a change; null where there was none.</summary>
/// <param name="What">For the message, such as <c>the material "wood"</c>.</param>
/// <param name="Files">By path.</param>
public sealed record MaterialStep(string What, IReadOnlyDictionary<string, (byte[]? Before, byte[]? After)> Files);

/// <summary>A change of materials that a person or an agent made in Fluint.</summary>
/// <param name="Text">What happened, as a sentence.</param>
/// <param name="Materials">The names of the materials.</param>
/// <param name="IsUndo">Whether it took a change back.</param>
public sealed record MaterialChange(string Text, IReadOnlyList<string> Materials, bool IsUndo);
