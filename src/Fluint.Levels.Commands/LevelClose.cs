//
// LevelClose.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-close", "Closes the current level, together with everybody's undo history in it. The next open one becomes current.",
    Access = CommandAccess.Write)]
public sealed class LevelClose(LevelWorkspace? workspace = null) : LevelCommand<LevelClose.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var level = Level;
        if (level.IsModified && !arguments.Discard)
        {
            throw new LevelEditException("unsaved_changes", "The level has unsaved changes.",
                "Save it with level-save, or set discard to lose them.");
        }

        Workspace.Documents.Remove(level);
        Workspace.Current = Workspace.Documents.LastOrDefault();
        return Answer(new { Open = Workspace.Documents.Count }, $"Closed. {Workspace.Documents.Count} levels are still open.");
    }

    public sealed class Arguments
    {
        [Parameter("Close it even if that loses unsaved changes, including those of other users.")]
        public bool Discard
        {
            get;
            init;
        }
    }
}
