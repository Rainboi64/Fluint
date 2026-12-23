//
// LevelOpen.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-open", "Makes a level the current one: a .fluint file of the project folder, or one that is already open, by its number.",
    Access = CommandAccess.Write)]
public sealed class LevelOpen(LevelWorkspace? workspace = null, ILevelDocuments? documents = null, ILevelPaths? paths = null)
    : LevelCommand<LevelOpen.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var open = Workspace.Documents;
        LevelDocument? level;
        if (int.TryParse(arguments.Level, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            level = number >= 1 && number <= open.Count
                ? open[number - 1]
                : throw new LevelEditException("unknown_level", $"There is no open level {number}.",
                    open.Count == 0 ? "None is open." : $"Use 1 to {open.Count}, or a file name.");
        }
        else
        {
            var path = Need(paths).Resolve(Workspace.ProjectFolder, arguments.Level, ".fluint");
            level = open.FirstOrDefault(document => document.Path == path);
            if (level == null)
            {
                level = Need(documents).Open(path);
                open.Add(level);
            }
        }

        Workspace.Current = level;
        var name = level.Path == null ? "a level that was never saved" : Path.GetFileName(level.Path);
        return Answer(new { Number = open.IndexOf(level) + 1, File = level.Path == null ? null : Path.GetFileName(level.Path), Objects = level.Objects().Count },
            $"The current level is {name} with {level.Objects().Count} objects.");
    }

    public sealed class Arguments
    {
        [Parameter("A file name such as \"house.fluint\", relative to the project folder, or the number of an open level.")]
        public required string Level
        {
            get;
            init;
        }
    }
}
