//
// LevelHistoryCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Commands;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Commands;

[Command("level-history", "Undoes and redoes your own edits, never those of others. With begin and commit, everything in between becomes a " +
                          "single undo step; rollback takes it all back.",
    Access = CommandAccess.Write)]
public sealed class LevelHistoryCommand(LevelWorkspace? workspace = null, ILevelEditor? editor = null)
    : LevelCommand<LevelHistoryCommand.Arguments>(workspace)
{
    public enum Action
    {
        Undo,
        Redo,
        Begin,
        Commit,
        Rollback
    }

    protected override CommandResult Execute(Arguments arguments)
    {
        var edits = Need(editor);
        switch (arguments.Do)
        {
            case Action.Begin:
                edits.Begin(Session, arguments.Label);
                return Answer(new { Transaction = arguments.Label }, $"\"{arguments.Label}\" is open until you commit or roll back.");
            case Action.Commit:
                return Report(edits.Commit(Session));
            case Action.Rollback:
                return Report(edits.Rollback(Session));
            default:
                return Report(arguments.Do == Action.Undo ? edits.Undo(Session) : edits.Redo(Session));
        }

        CommandResult Report(EditResult result)
        {
            return Answer(result.Brief(Level), result.Summary(Level));
        }
    }

    public sealed class Arguments
    {
        [Parameter("What to do.")]
        public required Action Do
        {
            get;
            init;
        }

        [Parameter("With begin: what to call the undo step.")]
        public string Label
        {
            get;
            init;
        } = "edits";
    }
}
