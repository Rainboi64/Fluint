//
// LevelRepairCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[Command("level-repair", "Repairs a problem that level-check has found, as one undo step. Give its code, for example duplicate. " +
                         "Every repair was tried on a copy first, so afterwards the problem is gone and no new one has come, except overlaps, which are often meant.",
    Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class LevelRepairCommand(LevelWorkspace? workspace = null, ILevelChecker? checker = null, ILevelEditor? editor = null, IPrefabs? prefabs = null,
    IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelRepairCommand.Arguments>(workspace, prefabs, dispatcher)
{
    protected override bool IsSlow => true;

    protected override CommandResult Execute(Arguments arguments)
    {
        var (original, revision, level, isWanted) = OnMain(() => (Level, Level.ContentRevision, Level.CopyToRead(),
            Findings.AreAbout(Level, arguments.Objects.Length == 0 ? null : Need(editor).Find(Session, arguments.Objects))));
        var all = Need(checker).Check(level).Findings.Where(finding => finding.Code.Length > 0).ToList();
        var found = all.Where(finding => finding.Code == arguments.Problem && isWanted(finding)).ToList();
        if (found.Count == 0)
        {
            throw new LevelEditException("unknown_problem", $"There is no problem \"{arguments.Problem}\"{(arguments.Objects.Length == 0 ? "" : " with these objects")}.",
                all.Count == 0 ? "level-check finds nothing that has a code." : $"There are: {string.Join(", ", all.Select(finding => finding.Code).Distinct())}.");
        }

        if (found.Count > 1)
        {
            throw new LevelEditException("many_problems", $"There are {found.Count} problems \"{arguments.Problem}\".",
                $"Give objects as well: {string.Join("; ", found.Take(8).Select(finding => string.Join(", ", finding.Objects)))}.");
        }

        var repairs = checker!.RepairsFor(level, found)[0];
        if (repairs.Count == 0)
        {
            throw new LevelEditException("no_repair", $"Nothing is known that repairs this: {found[0].Message}", "Change it with level-edit, or say with level-accept that it is meant.");
        }

        var chosen = arguments.Repair == null ? repairs[0] : repairs.FirstOrDefault(repair => string.Equals(repair.Id, arguments.Repair, StringComparison.OrdinalIgnoreCase))
            ?? throw new LevelEditException("unknown_repair", $"There is no repair \"{arguments.Repair}\" for it.", $"There are: {string.Join(", ", repairs.Select(repair => repair.Id))}.");
        return OnMain(() =>
        {
            // It was tried on the level as it was.
            if (Level != original || Level.ContentRevision != revision)
            {
                throw new LevelEditException("changed", "The level was changed meanwhile, so nothing was repaired.", "Try it again.");
            }

            var title = chosen.Title.ToString();
            var result = Need(editor).ExecuteJson(Session, chosen.Operations, title);
            return result.Ok ? Answer(new { Repaired = found[0].Message, Repair = chosen.Id, Title = title, Edit = result.Brief(Level) }, $"{title}: repaired. It was: {found[0].Message}")
                : Failed(result.Error!, result, "Nothing was changed. ");
        });
    }

    public sealed class Arguments
    {
        [Parameter("The code of the problem, from level-check.")]
        public required string Problem
        {
            get;
            init;
        }

        [Parameter("Which one, when several have this code: names or ids of objects it is about.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("Which repair, by id. The first, which is the most likely, when left out.")]
        public string? Repair
        {
            get;
            init;
        }
    }
}
