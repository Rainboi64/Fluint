//
// ILevelLinks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Levels;

/// <summary>
///     Finds the levels and prefabs that refer to a file: copies of a prefab, faces made of a material. Ask before such a file goes
///     away or gets another name.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelLinks : IModule
{
    /// <summary>Everything that uses a file, or one in a folder: open levels with what is not saved yet, and the files of the others.</summary>
    /// <param name="path">A prefab, a material, or a folder. Anything else has no users.</param>
    /// <remarks>
    ///     It reads every level of the project, so not on every frame. Files that cannot be read are listed when what they would
    ///     refer to is somewhere in their text.
    /// </remarks>
    IReadOnlyList<LevelUser> UsersOf(string path);
}

/// <param name="Path">The file, or null for a level that was never saved.</param>
/// <param name="Document">The open level, or null when only the file is known.</param>
public sealed record LevelUser(string? Path, LevelDocument? Document)
{
    public override string ToString()
    {
        return Path ?? "a level that was never saved";
    }
}
