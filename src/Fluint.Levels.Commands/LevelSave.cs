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
// because the caller cannot name any file: ILevelPaths keeps it inside the project folder and to one file type, and
// nothing is replaced unless the caller says so.
[Command("level-save", "Saves the current level as a .fluint file in the project folder.", Access = CommandAccess.Write)]
public sealed class LevelSave(LevelWorkspace? workspace = null, ILevelDocuments? documents = null, ILevelPaths? paths = null)
    : LevelCommand<LevelSave.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var level = Level;
        string? path = null;
        if (!string.IsNullOrEmpty(arguments.File))
        {
            path = Need(paths).Resolve(Workspace.ProjectFolder, arguments.File, ".fluint");
            if (path != level.Path)
            {
                ProjectFiles.CheckFree(path, arguments.Overwrite);
                if (Workspace.Documents.Any(other => other != level && other.Path == path))
                {
                    throw new LevelEditException("file_in_use", $"{arguments.File} is open as another level.", "Close that one first, or use another name.");
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }

        Need(documents).Save(level, path);
        return Answer(new { File = Path.GetRelativePath(Workspace.ProjectFolder, level.Path!), FullPath = level.Path, Objects = level.Objects().Count },
            $"Saved {level.Objects().Count} objects to {level.Path}.");
    }

    public sealed class Arguments
    {
        [Parameter("File name relative to the project folder, such as \"house.fluint\". May be left out once the level has a file.")]
        public string? File
        {
            get;
            init;
        }

        [Parameter("Replace a file that already exists and belongs to another level.")]
        public bool Overwrite
        {
            get;
            init;
        }
    }
}
