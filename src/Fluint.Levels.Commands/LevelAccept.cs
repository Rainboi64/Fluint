//
// LevelAccept.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[Command("level-accept", "Says that problems from level-check are meant, for example that beams go into a wall. They are not reported any more, for nobody, and no note shows them. " +
                         "Saved with the level, and one undo step however many they are. level-check with accepted lists them.",
    Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public sealed class LevelAccept(LevelWorkspace? workspace = null, ILevelChecker? checker = null, ILevelEditor? editor = null, IPrefabs? prefabs = null,
    IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelAccept.Arguments>(workspace, prefabs, dispatcher)
{
    protected override bool IsSlow => true;

    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.Objects.Length == 0 && !arguments.All)
        {
            throw new LevelEditException("no_objects", "It was not said which objects are meant.", "Give objects, or set all for the whole level.");
        }

        var (level, isWanted) = OnMain(() => (Level.CopyToRead(), Findings.AreAbout(Level, arguments.Objects.Length == 0 ? null : Need(editor).Find(Session, arguments.Objects), arguments.Objects.Length > 1)));
        var report = Need(checker).Check(level);
        var all = (arguments.Undo ? report.Accepted : report.Findings).Where(finding => finding.About.Count > 0).ToList();
        // Parts of two copies can overlap in many places. That is one problem between the two.
        var found = all.Where(finding => finding.Code == arguments.Problem && isWanted(finding)).DistinctBy(finding => (finding.About[0], finding.About[^1])).ToList();
        if (found.Count == 0)
        {
            throw new LevelEditException("unknown_problem", $"There is no problem \"{arguments.Problem}\" here{(arguments.Undo ? " that was accepted" : "")}.",
                all.Count == 0 ? null : $"There are: {string.Join(", ", all.Select(finding => finding.Code).Distinct())}. Of two objects that overlap, give one or both.");
        }

        var operations = LevelJson.Serialize(found.Select(finding => new { op = "accept_problem", problem = finding.Code, objects = finding.About.Select(id => id.ToString()), accepted = !arguments.Undo }));
        return OnMain(() =>
        {
            var result = Need(editor).ExecuteJson(Session, operations, arguments.Undo ? $"not meant: {arguments.Problem}" : $"meant: {arguments.Problem}");
            return result.Ok
                ? Answer(new { Problem = arguments.Problem, found.Count, Accepted = !arguments.Undo }, arguments.Undo ? $"{found.Count} are reported again." : $"{found.Count} are accepted as meant.")
                : Failed(result.Error!, result, "Nothing was changed. ");
        });
    }

    public sealed class Arguments
    {
        [Parameter("The code of the problem, from level-check, for example overlap.")]
        public required string Problem
        {
            get;
            init;
        }

        [Parameter("One object or group: all problems with this code that it has with anything. Several: only those between them.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("Every problem with this code in the level.")]
        public bool All
        {
            get;
            init;
        }

        [Parameter("They are not meant after all, and are reported again.")]
        public bool Undo
        {
            get;
            init;
        }
    }
}
