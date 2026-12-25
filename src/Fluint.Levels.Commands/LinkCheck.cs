//
// LinkCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Commands;

/// <summary>Keeps files that levels refer to where they are: levels hold the path of a prefab and the name of a material.</summary>
internal static class LinkCheck
{
    /// <param name="links">Knows who uses what.</param>
    /// <param name="path">A file or a folder that is about to go away.</param>
    /// <param name="goesWithIt">Whether files inside the folder do not matter, because they go away as well.</param>
    /// <exception cref="LevelEditException">It is used. The message says where.</exception>
    public static void Refuse(ILevelLinks links, string path, bool goesWithIt)
    {
        var users = links.UsersOf(path).Where(user => !goesWithIt || user.Path == null || !user.Path.StartsWith(path + "/", StringComparison.Ordinal))
            .Select(user => user.ToString()).Distinct().Order(StringComparer.Ordinal).ToList();
        if (users.Count == 0)
        {
            return;
        }

        const int most = 10;
        var where = $"{string.Join(", ", users.Take(most))}{(users.Count > most ? $" and {users.Count - most} more" : "")}";
        if (MaterialFiles.NameOf(path) is { } name)
        {
            throw new LevelEditException("material_in_use", $"The material \"{name}\" is used in {where}, which would look different.",
                "Leave it where it is. Or set break_links: the faces keep the name and look as it suggests, until there is a file for it again.");
        }

        if (ScriptFiles.IsScript(path))
        {
            throw new LevelEditException("script_in_use", $"Objects in {where} have the script \"{path}\", and would stop doing what it says.",
                "Leave it where it is. Or set break_links: the objects keep the name, and do nothing until a script is at the old path again.");
        }

        throw LevelFiles.IsPrefab(path)
            ? new LevelEditException("prefab_in_use", $"There are copies of \"{path}\" in {where}, which would lose what they show.",
                "Leave it where it is. Or set break_links: the copies stay in the levels but show a placeholder until a prefab is at the old path again.")
            : new LevelEditException("folder_in_use", $"Prefabs or materials in \"{path}\" are used in {where}, which would lose what they show.",
                "Leave it where it is. Or set break_links: copies of prefabs show a placeholder, and materials look as their names suggest, until the files are back.");
    }
}
