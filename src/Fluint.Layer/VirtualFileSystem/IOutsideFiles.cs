//
// IOutsideFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.VirtualFileSystem;

/// <summary>
///     The way in and out for files where the project itself is out of a person's reach, as in a page: there it is in the memory of the browser. A host
///     that needs this registers it with <c>ModuleCollection.AddInstance</c>. On a computer a project is a folder, so nobody does and the menu has nothing
///     of it.
/// </summary>
public interface IOutsideFiles
{
    /// <summary>Projects that come with the program, to begin with.</summary>
    IReadOnlyList<OutsideProject> Samples
    {
        get;
    }

    /// <summary>Lets the person choose a file of their computer. What they have chosen comes later, see <see cref="TakeArrived" />, or never.</summary>
    void AskForFile();

    /// <summary>Fetches one of <see cref="Samples" />, which comes later as well.</summary>
    void AskForSample(string id);

    /// <summary>The picture of one of <see cref="Samples" />, or null as long as there is none.</summary>
    TextureView? PictureOf(string id)
    {
        return null;
    }

    /// <summary>
    ///     What opens the project that has arrived, once for each. It was looked at already, so it works. It takes the place of everything that is open:
    ///     ask about unsaved changes before calling it.
    /// </summary>
    Action? TakeArrived();

    /// <summary>Gives the person a file.</summary>
    /// <param name="name">Without a folder.</param>
    /// <param name="content">What is in it.</param>
    void Give(string name, byte[] content);
}

/// <param name="Id">For <see cref="IOutsideFiles.AskForSample" />.</param>
/// <param name="Title">For the person.</param>
public sealed record OutsideProject(string Id, string Title)
{
    /// <summary>Where it is on the start screen, from 0. Null when it is not there and only in the menu.</summary>
    public int? Place
    {
        get;
        init;
    }
}
