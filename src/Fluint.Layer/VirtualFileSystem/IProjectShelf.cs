//
// IProjectShelf.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Layer.VirtualFileSystem;

/// <summary>
///     The projects of a person where they cannot see a folder with them, as in a page: the browser keeps them. A host that needs this registers it with
///     <c>ModuleCollection.AddInstance</c>, as <see cref="IOutsideFiles" />.
/// </summary>
/// <remarks>
///     For the main thread. What is asked for here is done a little later, because a browser answers later: what came of it is seen in <see cref="All" />,
///     <see cref="Current" /> and <see cref="Problem" />. What cannot work at all is refused at once with a <see cref="LevelEditException" />.
/// </remarks>
public interface IProjectShelf
{
    /// <summary>The id of the panel that shows them, when a module brings one.</summary>
    const string Panel = "projects";

    /// <summary>What is kept, the one that was changed last first. Before all others comes the one that is open, or was open the last time. The same object as long as nothing has changed.</summary>
    IReadOnlyList<ShelvedProject> All
    {
        get;
    }

    /// <summary>The <see cref="ShelvedProject.Id" /> of the one that is open. Null as long as nothing of it is kept, such as a sample that nobody has changed.</summary>
    string? Current
    {
        get;
    }

    /// <summary>Whether everything that was done is kept by now. What is open can then give way to something else without a question.</summary>
    bool IsKept
    {
        get;
    }

    /// <summary>How much room there is, or null when nobody knows.</summary>
    ShelfRoom? Room
    {
        get;
    }

    /// <summary>What does not work now, in a sentence for the person, or null.</summary>
    string? Problem
    {
        get;
    }

    /// <summary>Whether a folder of the computer can be a project here.</summary>
    bool HasFolders
    {
        get;
    }

    /// <summary>A small picture of it, or null as long as there is none.</summary>
    TextureView? PictureOf(string id);

    /// <summary>Begins an empty project and opens it.</summary>
    /// <param name="name">Null for a name that is free.</param>
    void New(string? name = null);

    /// <summary>Begins a project with these files and opens it, such as a copy of a <see cref="Sample" />. It is kept once somebody changes something.</summary>
    /// <param name="name">What it is called. It gets a number when there is one of that name.</param>
    /// <param name="files">With a level among them, or <see cref="LevelOperations.FileName" />.</param>
    void Begin(string name, IReadOnlyList<ProjectFile> files);

    void Open(string id);

    /// <summary>Lets the person choose a folder of their computer, and opens that. Everything is then read from there and written there.</summary>
    void OpenFolder();

    void Rename(string id, string name);

    /// <summary>One more with the same content, under a name that is free.</summary>
    void Copy(string id);

    /// <summary>There is no way back: ask the person first. A folder of their computer stays as it is, and is only no longer in the list.</summary>
    void Delete(string id);

    /// <summary>Gives the person the project that is open as one <c>.zip</c> file: the folder that it is on a computer, with the levels as they are now.</summary>
    void Give();
}

/// <param name="Id">Never changes.</param>
/// <param name="Name">What the person calls it. No two have the same.</param>
/// <param name="Changed">When something in it was changed last.</param>
/// <param name="Size">In bytes.</param>
/// <param name="IsFolder">Whether it is a folder of the computer.</param>
/// <param name="IsElsewhere">Whether it is open in another window of the same program, which then is the only one that changes it.</param>
public sealed record ShelvedProject(string Id, string Name, DateTime Changed, long Size, bool IsFolder = false, bool IsElsewhere = false);

/// <param name="Used">In bytes.</param>
/// <param name="Limit">How much there may be at the most.</param>
/// <param name="IsSafe">Whether it stays until the person deletes it. Otherwise it may be thrown away when the computer runs out of room.</param>
public sealed record ShelfRoom(long Used, long Limit, bool IsSafe)
{
    /// <summary>Whether it is time to say something.</summary>
    public bool IsNearlyFull => Limit - Used < Math.Max(50_000_000, Limit / 20);
}
