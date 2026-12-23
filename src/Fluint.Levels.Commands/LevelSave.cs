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
        var path = string.IsNullOrEmpty(arguments.File) ? LevelFiles.SavePathOf(level) : PathFor(arguments.File);
        if (path != null && Workspace.Documents.Any(other => other != level && other.Path == path))
        {
            throw new LevelEditException("file_in_use", $"{path} is open as another level.", "Close that one first, or use another name.");
        }

        Need(documents).Save(level, path, arguments.Overwrite);
        var old = before != null && LevelFiles.IsOld(before) ? $" The old file {before} was left as it was." : "";
        return Answer(new { File = level.Path, FullPath = FullPath(level.Path!), Objects = level.Objects().Count, OldFileKept = old == "" ? null : before },
            $"Saved {level.Objects().Count} objects to {level.Path}.{old}");
    }

    private static string PathFor(string name)
    {
        return LevelFiles.IsLevel(name) || LevelFiles.IsPrefab(name) || Path.GetExtension(name) == ""
            ? LevelFiles.PathFor(name)
            : throw new LevelEditException("invalid_path", $"\"{name}\" does not end in {LevelFiles.Extension}.",
                $"Levels are saved as text. Give a name like \"{Path.GetFileNameWithoutExtension(name)}\".");
    }

    public sealed class Arguments
    {
        [Parameter("A name such as \"house\", which is saved as levels/house.level, \"door.prefab\", which is saved as prefabs/door.prefab, or a path in the project. May be left out once the level has a file.")]
        public string? File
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
