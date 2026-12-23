//
// LevelNew.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-new", "Starts an empty level and makes it the current one. Other open levels stay open.", Access = CommandAccess.Write)]
public sealed class LevelNew(LevelWorkspace? workspace = null, ILevelDocuments? documents = null)
    : LevelCommand<NoArguments>(workspace)
{
    protected override CommandResult Execute(NoArguments arguments)
    {
        var level = Need(documents).Create();
        Workspace.Documents.Add(level);
        Workspace.Current = level;
        var number = Workspace.Documents.Count;
        return Answer(new { Number = number }, $"Level {number} is new and empty.");
    }
}
