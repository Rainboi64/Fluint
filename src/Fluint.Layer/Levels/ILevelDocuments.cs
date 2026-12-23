//
// ILevelDocuments.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     Creates documents and moves them to and from project files. Stateless: it does not remember what it opened.
///     Keep the documents in <see cref="LevelWorkspace" /> or your own field.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelDocuments : IModule
{
    /// <summary>A new, empty document that is not in a file yet.</summary>
    LevelDocument Create();

    /// <summary>Reads a project file (<c>.fluint</c>).</summary>
    /// <exception cref="LevelEditException">The file does not exist, is no project file, or is damaged.</exception>
    LevelDocument Open(string path);

    /// <summary>
    ///     Writes the document to a project file. Either all of it is written or, if anything fails, the file stays
    ///     as it was.
    /// </summary>
    /// <param name="document">What to save. It afterwards counts as unmodified and remembers the path.</param>
    /// <param name="path">Null means the file it came from.</param>
    /// <exception cref="LevelEditException">No path is known, or the file cannot be written.</exception>
    void Save(LevelDocument document, string? path = null);
}

/// <summary>
///     Stores a level in a file as rows of text. Implemented by the host, not by a module.
/// </summary>
/// <remarks>
///     The project file is a SQLite database, and SQLite needs a native library that is only found next to the
///     executable. So the host implements this contract and registers it with <c>ModuleCollection.AddInstance</c>,
///     as it does for <see cref="Storage.IApplicationStorage" />; it is no <see cref="IModule" /> and the scan never finds
///     it. It knows nothing about component types: <see cref="ILevelDocuments" /> turns components into text and
///     back, so new kinds of components need no change on the host side.
/// </remarks>
public interface ILevelFileStore
{
    /// <summary>Replaces the contents of the file, in one transaction. Creates the file when there is none.</summary>
    /// <exception cref="LevelEditException">The file is something else, or cannot be written.</exception>
    void Write(string path, LevelFile content);

    /// <exception cref="LevelEditException">The file does not exist, is something else, or is damaged.</exception>
    LevelFile Read(string path);
}

/// <summary>The contents of a project file.</summary>
/// <param name="Objects">Every object, including those without components.</param>
/// <param name="Components">The components.</param>
/// <param name="Metadata">Facts about the file as a whole, such as the unit and the axes.</param>
public sealed record LevelFile(IReadOnlyList<StableId> Objects, IReadOnlyList<LevelFileComponent> Components,
    IReadOnlyDictionary<string, string> Metadata);

/// <summary>One component as text.</summary>
/// <param name="ObjectId">The object it belongs to.</param>
/// <param name="TypeName">The component's stable name, for example <c>fluint.solid</c>.</param>
/// <param name="Json">Its value.</param>
public readonly record struct LevelFileComponent(StableId ObjectId, string TypeName, string Json);
