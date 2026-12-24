//
// IFilePlacer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>Says how a kind of file becomes something in a level: when it is dragged into a view, or with the command <c>file-place</c>.</summary>
/// <remarks>
///     Every class that implements this is found by the module scan. It changes nothing by itself. It only names the operation, so
///     that placing a file is an ordinary edit, with an undo step and the checks of the operation, and an agent can do the same.
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IFilePlacer : IModule
{
    /// <summary>Whether it is for this file. Decided by the name alone, because it is asked while the mouse moves.</summary>
    /// <param name="path">In the project, for example <c>prefabs/door.prefab</c>.</param>
    bool CanPlace(string path);

    /// <summary>The operation that places the file, as <see cref="ILevelEditor.ExecuteJson" /> takes it.</summary>
    /// <param name="path">A file for which <see cref="CanPlace" /> is true.</param>
    /// <param name="position">Where in the level, on the grid already if the person wants that.</param>
    /// <exception cref="LevelEditException">This one cannot be placed. The message says why.</exception>
    JsonObject Place(string path, Vector3 position);
}

public static class FilePlacers
{
    /// <summary>The error code when no module can place a kind of file.</summary>
    public const string NotPlaceable = "not_placeable";

    /// <summary>The operation of the first one that can place this file.</summary>
    /// <exception cref="LevelEditException">Nobody can, or this file cannot be placed.</exception>
    public static JsonObject Place(this IEnumerable<IFilePlacer> placers, string path, Vector3 position)
    {
        return placers.OrderBy(placer => placer.GetType().FullName, StringComparer.Ordinal).FirstOrDefault(placer => placer.CanPlace(path))?.Place(path, position)
               ?? throw new LevelEditException(NotPlaceable, $"Nothing can place \"{path}\" in a level yet.", "Prefabs can be placed.");
    }
}
