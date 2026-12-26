//
// LevelChecker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Checks;

/// <summary>Finds the rules of all modules and runs them.</summary>
public sealed class LevelChecker(ModulePacket packet, ILevelEditor? editor = null) : ILevelChecker
{
    public IReadOnlyList<LevelRuleInfo> GetRules()
    {
        return Rules().Select(rule => new LevelRuleInfo(rule.Name, rule.Description,
            rule.Settings.Select(setting => setting with { Name = $"{rule.Name}.{setting.Name}" }).ToList())).ToList();
    }

    public LevelCheckReport Check(LevelDocument document, IReadOnlyCollection<string>? rules = null,
        IReadOnlyDictionary<string, double>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var all = Rules();
        var unknown = rules?.FirstOrDefault(name => all.TrueForAll(rule => rule.Name != name));
        if (unknown != null)
        {
            throw new LevelEditException("unknown_rule", $"There is no rule \"{unknown}\".",
                $"There are: {string.Join(", ", all.Select(rule => rule.Name))}.");
        }

        var known = all.SelectMany(rule => rule.Settings.Select(setting => $"{rule.Name}.{setting.Name}")).ToList();
        var missing = settings?.Keys.FirstOrDefault(name => !known.Contains(name));
        if (missing != null)
        {
            throw new LevelEditException("unknown_setting", $"There is no setting \"{missing}\".", $"There are: {string.Join(", ", known)}.");
        }

        var findings = new List<LevelFinding>();
        var failed = new List<string>();
        var chosen = all.Where(rule => rules is not { Count: > 0 } || rules.Contains(rule.Name)).ToList();
        foreach (var rule in chosen)
        {
            var values = rule.Settings.ToDictionary(setting => setting.Name,
                setting => settings != null && settings.TryGetValue($"{rule.Name}.{setting.Name}", out var value) ? value : setting.Default);
            try
            {
                findings.AddRange(rule.Check(new LevelRuleContext(document, values)).ToList().Select(finding => finding with { Rule = rule.Name }));
            }
            catch (Exception exception)
            {
                // Anybody can add rules. A broken one must not take away the results of the others.
                failed.Add($"{rule.Name}: {exception.Message}");
            }
        }

        return new LevelCheckReport(chosen.Select(rule => rule.Name).Except(failed.Select(text => text.Split(':')[0])).ToList(), findings, failed);
    }

    public IReadOnlyList<string> RulesForNotes(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. packet.GetInstances<ILevelRule>().Where(rule => rule.IsForNotes(document)).Select(rule => rule.Name)];
    }

    public IReadOnlyList<LevelRepair> RepairsFor(LevelDocument document, LevelFinding finding)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(finding);
        var able = finding.Code.Length == 0 || editor == null ? [] : packet.GetInstances<ILevelRepair>().Where(repair => repair.Codes.Contains(finding.Code)).OrderBy(repair => repair.GetType().FullName, StringComparer.Ordinal).ToList();
        if (able.Count == 0 || Rules().Find(rule => rule.Name == finding.Rule) is not { } rule)
        {
            return [];
        }

        var trial = document.Copy();
        var session = trial.OpenSession("check", LevelUserKind.Agent);
        var before = Look();
        var offered = new List<LevelRepair>();
        foreach (var repair in able.SelectMany(one => FoundBy(one, document, finding)))
        {
            if (!offered.Exists(other => other.Id == repair.Id) && Works(repair))
            {
                offered.Add(repair);
            }
        }

        return offered;

        bool Works(LevelRepair repair)
        {
            try
            {
                if (!editor!.ExecuteJson(session, repair.Operations).Ok || session.History.Undo.Count == 0)
                {
                    return false;
                }

                var after = Look();
                editor.Undo(session);
                return !after.Exists(finding.IsSameAs) && after.TrueForAll(one => before.Exists(one.IsSameAs));
            }
            catch (Exception)
            {
                // Something of another module failed. Then the button would fail too, and the copy may be damaged.
                trial = document.Copy();
                session = trial.OpenSession("check", LevelUserKind.Agent);
                return false;
            }
        }

        List<LevelFinding> Look()
        {
            return [.. rule.Check(new LevelRuleContext(trial, rule.Settings.ToDictionary(setting => setting.Name, setting => setting.Default))).Select(one => one with { Rule = rule.Name })];
        }
    }

    // Anybody can add repairs. A broken one must not take away those of the others.
    private static IReadOnlyList<LevelRepair> FoundBy(ILevelRepair repair, LevelDocument document, LevelFinding finding)
    {
        var found = new List<LevelRepair>();
        try
        {
            foreach (var one in repair.Find(document, finding))
            {
                found.Add(one);
            }
        }
        catch (Exception)
        {
            // What it had found until then is tried like everything else.
        }

        return found;
    }

    private List<ILevelRule> Rules()
    {
        return packet.GetInstances<ILevelRule>().OrderBy(rule => rule.Name, StringComparer.Ordinal).ToList();
    }
}
