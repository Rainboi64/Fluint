//
// IProjectStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;

namespace Fluint.Browser;

/// <summary>Where a browser keeps projects. Everything is only begun here: the answers come later, to <see cref="Shelf" />.</summary>
/// <remarks>The page has the other half in <c>store.js</c>. A test has one in memory.</remarks>
internal interface IProjectStore
{
    /// <summary>Whether a folder of the computer can be a project.</summary>
    bool HasFolders
    {
        get;
    }

    /// <summary>Reads a project and holds it, so that no other tab changes it. The answer is a <see cref="StoredProject" /> with the contents.</summary>
    void Read(string id);

    /// <summary>Lets go of it.</summary>
    void Release(string id);

    /// <summary>All of it or nothing. The answer is a <see cref="Saved" />.</summary>
    void Save(Saving what, byte[] content);

    /// <summary>These three are answered with a new <see cref="StoredList" />.</summary>
    void Rename(string id, string name);

    void Copy(string id, string name);

    void Delete(string id);

    /// <summary>Answered like <see cref="Read" />, or not at all when the person chooses none.</summary>
    void AskForFolder();

    /// <summary>Keeps this part of the window as the picture of a project once the next frame is drawn, and then does <see cref="ShowPicture" />.</summary>
    void TakePicture(string id, double x, double y, double width, double height);

    /// <summary>The answer is the pixels, or nothing when there is no picture.</summary>
    void ShowPicture(string id);
}

/// <param name="Path">In the project. What begins with <see cref="Keeper.Folder" /> is no file of it, but what was open.</param>
/// <param name="Changed">In milliseconds since 1970.</param>
/// <param name="Length">In bytes. The contents of several files come as one, in the order of the list.</param>
internal sealed record StoredFile(string Path, double Changed, int Length);

/// <param name="Id">Never changes.</param>
/// <param name="Name">What the person calls it.</param>
/// <param name="Version">Counts how often it was saved.</param>
/// <param name="IsFolder">Whether it is a folder of the computer.</param>
/// <param name="Files">What is in it.</param>
/// <param name="Problem">Why it cannot be read: "elsewhere", "gone", "denied", "big", or something else in words. Null when it was read.</param>
internal sealed record StoredProject(string Id, string Name, int Version, bool IsFolder, IReadOnlyList<StoredFile> Files, string? Problem = null);

/// <param name="Version">The one this follows. Another tab may have saved meanwhile.</param>
/// <param name="IsNew">Whether it is not in the store yet.</param>
/// <param name="Files">What is new or was changed.</param>
/// <param name="Deleted">Paths that are gone.</param>
internal sealed record Saving(string Id, string Name, int Version, bool IsNew, bool IsFolder, IReadOnlyList<StoredFile> Files, IReadOnlyList<string> Deleted);

/// <param name="Id">Of the project.</param>
/// <param name="Result">"ok", "full", "none" when this browser keeps nothing, "conflict" when somebody else has saved, or "again" when a file of a folder was changed outside.</param>
internal sealed record Saved(string Id, string Result);

/// <summary>What another program has done in a folder of the computer.</summary>
internal sealed record ChangedOutside(string Id, IReadOnlyList<StoredFile> Files, IReadOnlyList<string> Deleted);

internal sealed record StoredEntry(string Id, string Name, double Changed, double Size, bool IsFolder, bool IsElsewhere);

internal sealed record StoredRoom(double Used, double Limit, bool IsSafe);

/// <param name="Projects">Those of all tabs.</param>
/// <param name="Room">Null when the browser does not say.</param>
/// <param name="KeepsNothing">When it has no store at all.</param>
/// <param name="Last">The id of the one that was open last, in this tab or else in any. Null when nobody knows.</param>
internal sealed record StoredList(IReadOnlyList<StoredEntry> Projects, StoredRoom? Room, bool KeepsNothing = false, string? Last = null);
