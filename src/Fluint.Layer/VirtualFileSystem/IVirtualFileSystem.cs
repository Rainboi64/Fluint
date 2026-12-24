//
// IVirtualFileSystem.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels;

namespace Fluint.Layer.VirtualFileSystem;

/// <summary>
///     The files of the open project: levels, prefabs, textures. Every file of a project is read and written through this, so
///     that a project can be a folder today and one packed file later without a change in any caller.
/// </summary>
/// <remarks>
///     <para>
///         <b>Paths</b> are relative to the project and look like <c>textures/brick.png</c>. A file has exactly one path, so
///         paths can be compared as text: always <c>/</c>, never <c>..</c> or an absolute path, and capitals exactly as in the
///         project, also where the disk would not care. A new name has to work on Windows, macOS and Linux. Names that start with
///         a dot (<c>.git</c>, <c>.trash</c>) and links are not part of the project: they are not listed and not reachable. The
///         same goes for folders that Fluint loads code from.
///     </para>
///     <para>
///         <b>Agents</b> can read the folder <c>chats</c> but not change anything in it: whatever a command of an agent asks for is
///         refused, so that no agent rewrites what was said.
///     </para>
///     <para>
///         <b>Changes.</b> There is no event on purpose: a subscription would keep a replaced module in memory. Remember
///         <see cref="Revision" /> and compare it.
///     </para>
///     <para>
///         <b>Errors.</b> Everything that cannot be done is a <see cref="LevelEditException" />, which says why and what would
///         be right. Any thread may call any member.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IVirtualFileSystem : IModule
{
    /// <summary>
    ///     Goes up when anything in the project changed, also when another program did it (Git, an image editor). Cheap enough to
    ///     read on every frame. Changes from outside show up after a moment, and one change can count more than once.
    /// </summary>
    long Revision
    {
        get;
    }

    /// <summary>What is directly in a folder, sorted by name. Empty when there is no such folder.</summary>
    /// <param name="folder">For example <c>textures</c>. Empty text means the project itself.</param>
    IReadOnlyList<FileEntry> List(string folder);

    /// <summary>The file or folder at this path, or null when there is none.</summary>
    FileEntry? Find(string path);

    /// <summary>The whole content of a file.</summary>
    byte[] Read(string path);

    /// <summary>
    ///     Writes a file, replacing what was there. Either all of it is written or the old file stays. Missing folders are made.
    /// </summary>
    void Write(string path, byte[] content);

    /// <summary>Makes a folder, and those around it. Nothing happens when it is there. Git does not keep empty ones.</summary>
    void CreateFolder(string path);

    /// <summary>Moves or renames a file or folder. Never replaces anything.</summary>
    /// <param name="from">A path in the project, or one that <see cref="Delete" /> returned: that brings it back.</param>
    /// <param name="to">The new path, including the name.</param>
    void Move(string from, string to);

    /// <summary>Takes a file or folder out of the project and keeps it in the trash.</summary>
    /// <returns>Where it is now. <see cref="Move" /> accepts it as the first path; nothing else does.</returns>
    string Delete(string path);

    /// <summary>How many times something was deleted that is still in the trash. It looks at the disk, so not on every frame.</summary>
    int CountTrash();

    /// <summary>Removes everything in the trash for good. Nothing brings it back.</summary>
    /// <returns>What <see cref="CountTrash" /> said before.</returns>
    int EmptyTrash();
}
