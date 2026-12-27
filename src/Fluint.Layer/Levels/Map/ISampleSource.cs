//
// ISampleSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Levels.Map;

/// <summary>Brings projects to look at and to play with. The start screen shows them, and opens a copy: what is here is never changed.</summary>
/// <example>
///     <code>
///         public sealed class Marbles : ISampleSource
///         {
///             public IReadOnlyList&lt;Sample&gt; Samples =>
///                 [new Sample("marbles", "Marble run", () => [new ProjectFile("levels/marbles.level", Level())]) { Picture = () => Png() }];
///         }
///     </code>
/// </example>
[Initialization(InitializationMethod.Instanced)]
public interface ISampleSource : IModule
{
    /// <summary>Asked for often, so it should cost nothing. Files and pictures are only read when somebody needs them.</summary>
    IReadOnlyList<Sample> Samples
    {
        get;
    }
}

/// <param name="Id">Unique among all samples, and never translated.</param>
/// <param name="Title">What it is called for the person, and what their copy is called.</param>
/// <param name="Files">
///     Reads the files of the project. One of them is a level, or <see cref="LevelOperations.FileName" />, from which a level is built.
/// </param>
public sealed record Sample(string Id, string Title, Func<IReadOnlyList<ProjectFile>> Files)
{
    /// <summary>Reads its picture, as the content of a picture file, five wide and three high or about that. It may be asked for beside the main thread.</summary>
    public Func<byte[]?>? Picture
    {
        get;
        init;
    }

    /// <summary>Lower ones come first. Those of Fluint itself are 0 to 3. Null for one that has no card on the start screen, because something else opens it, such as <see cref="Showings.Showing.Sample" />.</summary>
    public int? Place
    {
        get;
        init;
    } = 10;
}

/// <param name="Path">In the project, with <c>/</c> between the folders.</param>
/// <param name="Content">All of it.</param>
public sealed record ProjectFile(string Path, byte[] Content);
