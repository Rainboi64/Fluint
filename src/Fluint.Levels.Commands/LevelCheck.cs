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
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Commands;

[Command("level-check", "Looks for mistakes in the whole level: solids that overlap or float, duplicates, doorways that are too small or blocked, " +
                        "stairs that are too steep or too low, entities inside solids and broken geometry. Every finding names the objects and the place. " +
                        "Hidden objects are left out. Set explain to read what each rule notices, what it does not and its limits.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public sealed class LevelCheck(LevelWorkspace? workspace = null, ILevelChecker? checker = null, ILevelEditor? editor = null, IPrefabs? prefabs = null,
    IMaterialImages? images = null, IMainThreadDispatcher? dispatcher = null, IMaterialScripts? scripts = null)
    : LevelCommand<LevelCheck.Arguments>(workspace, prefabs)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        return WithImages(images, dispatcher, () => Check(arguments), scripts);
    }

    private CommandResult Check(Arguments arguments)
    {
        if (arguments.Explain)
        {
            var rules = Need(checker).GetRules();
            return Answer(new { Rules = rules }, TextFor($"{rules.Count} rules", () => string.Join('\n', rules.Select(rule =>
                $"{rule.Name}: {rule.Description}{string.Concat(rule.Settings.Select(setting => string.Create(CultureInfo.InvariantCulture,
                    $"\n    {setting.Name}={setting.Default?.ToString(CultureInfo.InvariantCulture) ?? "automatic"}  {setting.Description}")))}"))));
        }

        var report = Need(checker).Check(Level, arguments.Rules, Settings(arguments.Set));
        var findings = report.Findings;
        if (arguments.Objects.Length > 0)
        {
            var wanted = Need(editor).Find(Session, arguments.Objects).SelectMany(entity => Level.AllMembersOf(entity).Prepend(entity)).Select(Level.NameOf).ToHashSet();
            findings = findings.Where(finding => finding.Objects.Any(wanted.Contains)).ToList();
        }

        var headline = findings.Count == 0 ? $"Nothing found by {string.Join(", ", report.Rules)}." : $"{findings.Count} findings";
        if (report.Failed.Count > 0)
        {
            headline += $" These rules could not finish: {string.Join("; ", report.Failed)}";
        }

        var shown = findings.Take(arguments.Limit).ToList();
        var counts = new SortedDictionary<string, int>(findings.CountBy(finding => finding.Rule).ToDictionary(), StringComparer.Ordinal);
        return Answer(new
        {
            findings.Count,
            ByRule = counts.Count > 0 ? counts : null,
            Findings = shown.Select(finding => new { finding.Rule, finding.Message, finding.Objects, finding.Place }),
            NotListed = findings.Count > shown.Count ? findings.Count - shown.Count : (int?)null,
            Failed = report.Failed.Count > 0 ? report.Failed : null
        }, TextFor(headline, () => string.Concat(shown.Select(finding => string.Create(CultureInfo.InvariantCulture,
            $"{finding.Rule,-10} {finding.Message}{(finding.Place is { } at ? $" At {at.X:0.##} {at.Y:0.##} {at.Z:0.##}." : "")}\n"))) + headline));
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

        [Parameter("Only explain the rules and their limits, without checking anything.")]
        public bool Explain
        {
            get;
            init;
        }
    }
}
