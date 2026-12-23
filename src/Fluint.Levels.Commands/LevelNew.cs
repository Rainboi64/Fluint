//
// LevelNew.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-new", "Starts an empty level, or an empty prefab, and makes it the current one. Other open levels stay open.", Access = CommandAccess.Write)]
public sealed class LevelNew(LevelWorkspace? workspace = null, ILevelDocuments? documents = null)
    : LevelCommand<LevelNew.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var level = Need(documents).Create();
        level.IsPrefab = arguments.Prefab;
        Workspace.Documents.Add(level);
        Workspace.Current = level;
        var number = Workspace.Documents.Count;
        return Answer(new { Number = number }, arguments.Prefab
            ? $"Level {number} is a new, empty prefab. Its zero point is where a copy is placed."
            : $"Level {number} is new and empty.");
    }

    public sealed class Arguments
    {
        [Parameter("Start a prefab. level-save with a name such as \"door\" then makes prefabs/door.prefab. To make one from objects of a level, use the operation make_prefab.")]
        public bool Prefab
        {
            get;
            init;
        }
    }
}
