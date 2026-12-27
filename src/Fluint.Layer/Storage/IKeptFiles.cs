//
// IKeptFiles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;

namespace Fluint.Layer.Storage;

/// <summary>
///     Files that this program writes so that something survives when it ends unexpectedly, and those that others have left behind that way. They are beside the
///     <see cref="IApplicationStorage" />, never in a project.
/// </summary>
/// <remarks>
///     <para>
///         A host service like <see cref="IApplicationStorage" />, and absent where there is none, as in the page of a browser. That this program still lives is
///         known by it, and not by a module, so a module can be replaced and nothing is lost.
///     </para>
///     <para>
///         Every running program has files of its own. Those of a program that still runs are never found by another one. Whoever asks for something that somebody else
///         has taken meanwhile hears no. It can be used from every thread, one name by one of them at a time.
///     </para>
/// </remarks>
public interface IKeptFiles
{
    /// <summary>What programs have left behind that do not run any more. Looks at the disk.</summary>
    IReadOnlyList<KeptFile> FindLeft();

    /// <summary>What was thrown away here. It is there until this program ends.</summary>
    IReadOnlyList<KeptFile> ThrownAway
    {
        get;
    }

    /// <summary>Reads one of <see cref="FindLeft" /> or <see cref="ThrownAway" />.</summary>
    /// <exception cref="IOException">It is not there any more, or cannot be read.</exception>
    Stream Open(KeptFile file);

    /// <summary>Writes a file of this program, whole or not at all: until all of it is on the disk, the one from before is there.</summary>
    /// <param name="name">Letters and digits.</param>
    /// <param name="write">Writes what is in it.</param>
    /// <exception cref="IOException">There is no room, for example.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be written.</exception>
    void Write(string name, Action<Stream> write);

    /// <summary>Deletes a file of this program. Nothing happens when there is none.</summary>
    void Remove(string name);

    /// <summary>Makes something that was left behind a file of this program, in one step, so that nobody else can have it too.</summary>
    /// <returns>False when it is not there any more.</returns>
    bool TryTake(KeptFile file, string name);

    /// <summary>Takes something away that was left behind. It is deleted when this program ends, and <see cref="TryBringBack" /> puts it back until then.</summary>
    /// <returns>False when it is not there any more.</returns>
    bool TryThrowAway(KeptFile file);

    /// <summary>Puts back what <see cref="TryThrowAway" /> took away.</summary>
    bool TryBringBack(KeptFile file);

    /// <summary>Moves something that nobody can read out of the way, without deleting it.</summary>
    /// <returns>Where it is now.</returns>
    string SetAside(KeptFile file);
}

/// <param name="Program">Which run of the program has written it.</param>
/// <param name="Name">What that one called it.</param>
/// <param name="Changed">When, in universal time.</param>
/// <param name="Size">In bytes.</param>
public sealed record KeptFile(string Program, string Name, DateTime Changed, long Size);
