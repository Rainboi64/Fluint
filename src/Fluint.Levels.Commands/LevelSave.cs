//
// LevelSave.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

// Commands that write files the caller names are Dangerous by the rule in CommandAccess. These are only Write,
// because the caller cannot name any file: IVirtualFileSystem keeps it inside the project, this command keeps it to one
// file type, and nothing is replaced unless the caller says so.
[Command("level-save", "Saves the current level as a text file (.level) in the project, one object per line. Saving a prefab (.prefab) changes all copies of it.", Access = CommandAccess.Write)]
public sealed class LevelSave(LevelWorkspace? workspace = null, ILevelDocuments? documents = null)
    : LevelCommand<LevelSave.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var level = Level;
        var before = level.Path;
        var path = string.IsNullOrEmpty(arguments.File) ? LevelFiles.SavePathOf(level) : PathFor(level, arguments.File);
        if (path != null && Workspace.Documents.Any(other => other != level && other.Path == path))
        {
            throw new LevelEditException("file_in_use", $"{path} is open as another level.", "Close that one first, or use another name.");
        }

        if (arguments.Copy)
        {
            if (string.IsNullOrEmpty(arguments.File))
            {
                throw new LevelEditException("no_path", "A copy needs a name.", "Give one such as \"house-2\", or \"house.prefab\" to make a prefab of the level.");
            }

            Need(documents).SaveCopy(level, path!, arguments.Overwrite);
            return Answer(new { File = path, FullPath = FullPath(path!), Objects = level.Objects().Count },
                $"Saved a copy with {level.Objects().Count} objects to {path}. The current level is still {level.Path ?? "one that was never saved"}.");
        }

        Need(documents).Save(level, path, arguments.Overwrite);
        var old = before != null && LevelFiles.IsOld(before) ? $" The old file {before} was left as it was." : "";
        return Answer(new { File = level.Path, FullPath = FullPath(level.Path!), Objects = level.Objects().Count, OldFileKept = old == "" ? null : before },
            $"Saved {level.Objects().Count} objects to {level.Path}.{old}");
    }

    private static string PathFor(LevelDocument level, string name)
    {
        return LevelFiles.IsLevel(name) || LevelFiles.IsPrefab(name) || Path.GetExtension(name) == ""
            ? LevelFiles.PathFor(level, name)
            : throw new LevelEditException("invalid_path", $"\"{name}\" does not end in {LevelFiles.Extension}.",
                $"Levels are saved as text. Give a name like \"{Path.GetFileNameWithoutExtension(name)}\".");
    }

    public sealed class Arguments
    {
        [Parameter("A name such as \"house\", which is saved as levels/house.level, \"door.prefab\", which is saved as prefabs/door.prefab, or a path in the project. A prefab stays a prefab: \"door\" is prefabs/door.prefab then. May be left out once the level has a file.")]
        public string? File
        {
            get;
            init;
        }

        [Parameter("Write a copy under this name and leave the current level as it is, with its own file and its unsaved changes. With \"house.prefab\" the copy is a prefab, and the zero point of the level is where its copies are placed.")]
        public bool Copy
        {
            get;
            init;
        }

        [Parameter("Replace a file that belongs to another level, or that something else changed since this level was opened.")]
        public bool Overwrite
        {
            get;
            init;
        }
    }
}
