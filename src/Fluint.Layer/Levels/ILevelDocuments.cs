//
// ILevelDocuments.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.IO;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     Creates documents and moves them to and from the files of the project. Stateless: it does not remember what it opened.
///     Keep the documents in <see cref="LevelWorkspace" /> or your own field.
/// </summary>
/// <remarks>
///     A level is a text file (<c>.level</c>) with one object per line, so that Git shows and merges changes object by object.
///     Files of older versions (<c>.fluint</c>, a database) can be opened but are never written: such a level is saved as a new
///     file. All paths are those of <see cref="VirtualFileSystem.IVirtualFileSystem" />.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelDocuments : IModule
{
    /// <summary>A new, empty document that is not in a file yet.</summary>
    LevelDocument Create();

    /// <summary>Reads a level, in the new or the old form.</summary>
    /// <exception cref="LevelEditException">The file does not exist, is no level, or is damaged. It says in which line.</exception>
    LevelDocument Open(string path);

    /// <summary>
    ///     Writes the document to a <c>.level</c> file. Either all of it is written or, if anything fails, the file stays
    ///     as it was.
    /// </summary>
    /// <param name="document">What to save. It afterwards counts as unmodified and remembers the path.</param>
    /// <param name="path">Null means the file it came from; see <see cref="LevelFiles.SavePathOf" />.</param>
    /// <param name="overwrite">
    ///     Replace the file also when it holds something this document does not come from: another level, or what another
    ///     program wrote since (<see cref="HasChangedOnDisk" />).
    /// </param>
    /// <exception cref="LevelEditException">
    ///     No path is known, the file cannot be written, or it would need <paramref name="overwrite" />: then the code is
    ///     <c>file_exists</c> or <c>changed_on_disk</c>.
    /// </exception>
    void Save(LevelDocument document, string? path = null, bool overwrite = false);

    /// <summary>
    ///     Writes what is in the document to another file, and leaves the document as it is: it keeps its own file and its
    ///     unsaved changes. With a path that ends in <c>.prefab</c> a level becomes a prefab, whose origin is the zero point of the level.
    /// </summary>
    /// <param name="document">What to write.</param>
    /// <param name="path">Not the file of the document itself.</param>
    /// <param name="overwrite">Replace what is there.</param>
    /// <exception cref="LevelEditException">As <see cref="Save" />, or it cannot be a prefab, see <see cref="IPrefabs.CheckUsable" />.</exception>
    void SaveCopy(LevelDocument document, string path, bool overwrite = false);

    /// <summary>What <see cref="Save" /> would write now, for somebody who takes it elsewhere than into the project. Nothing is changed or remembered.</summary>
    byte[] ToBytes(LevelDocument document);

    /// <summary>Reads what <see cref="ToBytes" /> has given. The document is not in a file yet.</summary>
    /// <exception cref="LevelEditException">It is something else, or is damaged.</exception>
    LevelDocument FromBytes(byte[] content);

    /// <summary>Begins to follow a level with what <see cref="ToBytes" /> would give, for whoever needs that again and again.</summary>
    /// <param name="isPrefab">See <see cref="LevelDocument.IsPrefab" />.</param>
    ILevelDraft Draft(bool isPrefab);

    /// <summary>
    ///     Whether the document's file was changed, moved or deleted by something else since it was opened or saved, for
    ///     example by a Git checkout. False for a document without a file. It reads the file.
    /// </summary>
    bool HasChangedOnDisk(LevelDocument document);
}

/// <summary>
///     The file of a level that goes on changing. Only the lines of the objects that have changed are made anew, so it costs little to have it up to date, however large
///     the level is. It belongs to one thread at a time, which can be another one than that of the level.
/// </summary>
public interface ILevelDraft
{
    /// <summary>How many bytes <see cref="WriteTo" /> writes.</summary>
    long Length
    {
        get;
    }

    /// <summary>Takes over what has changed, with a pause after every object. All news have to be told, one after the other.</summary>
    IEnumerable<object?> Taking(LevelNews news);

    /// <summary>Writes the file as it is after the last news.</summary>
    void WriteTo(Stream stream);
}

/// <summary>
///     Reads the levels of older versions. Implemented by the host, not by a module.
/// </summary>
/// <remarks>
///     Such a file is a SQLite database, and SQLite needs a native library that is only found next to the executable. So the
///     host implements this contract and registers it with <c>ModuleCollection.AddInstance</c>, as it does for
///     <see cref="Storage.IApplicationStorage" />; it is no <see cref="IModule" /> and the scan never finds it. It gets the
///     content and not a path, so the file itself is never touched, and it knows nothing about component types.
/// </remarks>
public interface ILevelFileStore
{
    /// <param name="content">The bytes of the <c>.fluint</c> file.</param>
    /// <param name="log">
    ///     Those of the file beside it that ends in <c>-wal</c>. There is one when the program was ended while saving, and it
    ///     holds the last changes.
    /// </param>
    /// <exception cref="LevelEditException">It is something else, or is damaged.</exception>
    LevelFile Read(byte[] content, byte[]? log = null);
}

/// <summary>The contents of a level's file, whatever its form.</summary>
/// <param name="Objects">Every object, including those without components.</param>
/// <param name="Components">The components.</param>
public sealed record LevelFile(IReadOnlyList<StableId> Objects, IReadOnlyList<LevelFileComponent> Components);

/// <summary>One component as text.</summary>
/// <param name="ObjectId">The object it belongs to.</param>
/// <param name="TypeName">The component's stable name, for example <c>fluint.solid</c>.</param>
/// <param name="Json">Its value.</param>
public readonly record struct LevelFileComponent(StableId ObjectId, string TypeName, string Json);
