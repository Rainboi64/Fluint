//
// LevelCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[Command("level-check", "Looks for mistakes in the whole level: solids that overlap or float, duplicates, doorways that are too small or blocked, " +
                        "stairs that are too steep or too low, entities inside solids and broken geometry. Every finding names the objects and the place. " +
                        "Hidden objects are left out. level-repair repairs what has repairs, and level-accept says that something is meant. Set explain to read what each rule notices, what it does not and its limits.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public sealed class LevelCheck(LevelWorkspace? workspace = null, ILevelChecker? checker = null, ILevelEditor? editor = null, IPrefabs? prefabs = null,
    IMainThreadDispatcher? dispatcher = null)
    : LevelCommand<LevelCheck.Arguments>(workspace, prefabs, dispatcher)
{
    protected override bool IsSlow => true;

    protected override CommandResult Execute(Arguments arguments)
    {
        if (arguments.Explain)
        {
            var rules = Need(checker).GetRules();
            return Answer(new { Rules = rules }, TextFor($"{rules.Count} rules", () => string.Join('\n', rules.Select(rule =>
                $"{rule.Name}: {rule.Description}{string.Concat(rule.Settings.Select(setting => string.Create(CultureInfo.InvariantCulture,
                    $"\n    {setting.Name}={setting.Default?.ToString(CultureInfo.InvariantCulture) ?? "automatic"}  {setting.Description}")))}"))));
        }

        // In a large level the rules take seconds. The window does not wait for them: they look at a copy, on the thread of the caller.
        var (level, isWanted) = OnMain(() => (Level.CopyToRead(), Findings.AreAbout(Level, arguments.Objects.Length == 0 ? null : Need(editor).Find(Session, arguments.Objects))));
        var report = Need(checker).Check(level, arguments.Rules, Settings(arguments.Set));
        var (findings, accepted) = (report.Findings.Where(isWanted).ToList(), report.Accepted.Where(isWanted).ToList());
        if (arguments.Accepted)
        {
            (findings, accepted) = (accepted, []);
        }

        var headline = findings.Count == 0 ? $"Nothing found by {string.Join(", ", report.Rules)}." : $"{findings.Count} findings{(arguments.Accepted ? ", all of them accepted" : "")}";
        if (accepted.Count > 0)
        {
            headline += $" {accepted.Count} more are accepted as meant.";
        }

        if (report.Failed.Count > 0)
        {
            headline += $" These rules could not finish: {string.Join("; ", report.Failed)}";
        }

        var first = findings.Take(arguments.Limit).ToList();
        var shown = first.Zip(arguments.Accepted ? first.ConvertAll(_ => (IReadOnlyList<LevelRepair>)[]) : checker!.RepairsFor(level, first), (finding, repairs) => (Finding: finding, Repairs: repairs)).ToList();
        var counts = new SortedDictionary<string, int>(findings.CountBy(finding => finding.Rule).ToDictionary(), StringComparer.Ordinal);
        return Answer(new
        {
            findings.Count,
            ByRule = counts.Count > 0 ? counts : null,
            Findings = shown.Select(one => new
            {
                one.Finding.Rule, one.Finding.Message, one.Finding.Objects, one.Finding.Place, Code = one.Finding.Code.Length > 0 ? one.Finding.Code : null,
                Repairs = one.Repairs.Count > 0 ? one.Repairs.Select(repair => new { repair.Id, Title = repair.Title.ToString() }) : null
            }),
            NotListed = findings.Count > shown.Count ? findings.Count - shown.Count : (int?)null,
            Accepted = accepted.Count > 0 ? accepted.Count : (int?)null,
            Failed = report.Failed.Count > 0 ? report.Failed : null
        }, TextFor(headline, () => string.Concat(shown.Select(one => string.Create(CultureInfo.InvariantCulture,
            $"{one.Finding.Rule,-10} {one.Finding.Message}{(one.Finding.Place is { } at ? $" At {at.X:0.##} {at.Y:0.##} {at.Z:0.##}." : "")}{Findings.Repairs(one.Finding, one.Repairs)}\n"))) + headline));
    }

    private static Dictionary<string, double> Settings(string[] texts)
    {
        var values = new Dictionary<string, double>();
        foreach (var text in texts)
        {
            var parts = text.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            {
                throw new LevelEditException("invalid_setting", $"\"{text}\" is not a setting.", "Write name=value, for example door.min_width=0.8.");
            }

            values[parts[0]] = value;
        }

        return values;
    }

    public sealed class Arguments
    {
        [Parameter("Only these rules, for example overlap floating. All when left out.")]
        public string[] Rules
        {
            get;
            init;
        } = [];

        [Parameter("Other limits, as name=value: door.min_width=0.8.")]
        public string[] Set
        {
            get;
            init;
        } = [];

        [Parameter("Only findings about these objects or what is in these groups: names or ids.")]
        public string[] Objects
        {
            get;
            init;
        } = [];

        [Parameter("List at most this many findings.")]
        public int Limit
        {
            get;
            init;
        } = 50;

        [Parameter("List what was accepted as meant instead.")]
        public bool Accepted
        {
            get;
            init;
        }

        [Parameter("Only explain the rules and their limits, without checking anything.")]
        public bool Explain
        {
            get;
            init;
        }
    }
}
