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
public sealed class LevelChecker(ModulePacket packet) : ILevelChecker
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

    private List<ILevelRule> Rules()
    {
        return packet.GetInstances<ILevelRule>().OrderBy(rule => rule.Name, StringComparer.Ordinal).ToList();
    }
}
