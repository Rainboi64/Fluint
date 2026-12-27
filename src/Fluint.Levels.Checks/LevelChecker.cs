//
// LevelChecker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Checks;

/// <summary>Finds the rules of all modules and runs them.</summary>
public sealed class LevelChecker(ModulePacket packet, ILevelEditor? editor = null) : ILevelChecker
{
    // Of one piece of looking. In between, a program with a single thread draws a picture.
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(2), Long = TimeSpan.FromMilliseconds(6);

    private const int MostAtOnce = 512;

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

        var (findings, accepted) = (new List<LevelFinding>(), new List<LevelFinding>());
        var failed = new List<string>();
        var chosen = all.Where(rule => rules is not { Count: > 0 } || rules.Contains(rule.Name)).ToList();
        var parts = new LevelRuleParts(document);
        foreach (var rule in chosen)
        {
            var values = rule.Settings.ToDictionary(setting => setting.Name,
                setting => settings != null && settings.TryGetValue($"{rule.Name}.{setting.Name}", out var value) ? value : setting.Default);
            try
            {
                foreach (var finding in rule.Check(new LevelRuleContext(parts, values)).ToList())
                {
                    (document.IsAccepted(finding.Code, finding.About) ? accepted : findings).Add(finding with { Rule = rule.Name });
                }
            }
            catch (Exception exception)
            {
                // Anybody can add rules. A broken one must not take away the results of the others.
                failed.Add($"{rule.Name}: {exception.Message}");
            }
        }

        return new LevelCheckReport(chosen.Select(rule => rule.Name).Except(failed.Select(text => text.Split(':')[0])).ToList(), findings, failed, accepted);
    }

    public bool Look(LevelProblems problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        var began = Stopwatch.GetTimestamp();
        if (problems.Waiting > 0)
        {
            var next = problems.Next();
            problems.Add(FindIn(problems.Parts, next, Rules().Where(rule => rule.IsForNotes)).Where(finding => finding.Short != null));
            var took = Stopwatch.GetElapsedTime(began);
            problems.AtOnce = took < Short ? Math.Min(problems.AtOnce * 2, MostAtOnce) : took > Long ? Math.Max(problems.AtOnce / 2, 1) : problems.AtOnce;
            return true;
        }

        // What can be repaired comes first: whoever goes from one to the next gets rid of those quickly.
        var able = packet.GetInstances<ILevelRepair>().SelectMany(repair => repair.Codes).ToHashSet();
        problems.Finish(finding => finding.IsOftenMeant ? 2 : able.Contains(finding.Code) ? 0 : 1);
        return false;
    }

    public IReadOnlyList<IReadOnlyList<LevelRepair>> RepairsFor(LevelDocument document, IReadOnlyList<LevelFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(findings);
        var known = editor == null ? [] : packet.GetInstances<ILevelRepair>().OrderBy(repair => repair.GetType().FullName, StringComparer.Ordinal).ToList();
        var rules = Rules();
        Trial? trial = null; // Only when there is something to try.
        return [.. findings.Select(Of)];

        IReadOnlyList<LevelRepair> Of(LevelFinding finding)
        {
            if (finding.Code.Length == 0 || rules.Find(rule => rule.Name == finding.Rule) is not { } rule)
            {
                return [];
            }

            var offered = new List<LevelRepair>();
            foreach (var repair in known.Where(one => one.Codes.Contains(finding.Code)).SelectMany(one => FoundBy(one, document, finding)))
            {
                if (offered.Exists(other => other.Id == repair.Id))
                {
                    continue;
                }

                trial ??= new Trial(document, editor!);
                try
                {
                    if (trial.Works(repair, finding, changed => FindAround(trial.Parts, changed, rule)))
                    {
                        offered.Add(repair);
                    }
                }
                catch (Exception)
                {
                    // Something of another module failed. Then the button would fail too, and the copy may be damaged.
                    trial = null;
                }
            }

            return offered;
        }

        // Its own rule, and what else would show a note.
        List<LevelFinding> FindAround(LevelRuleParts parts, IReadOnlySet<StableId> changed, ILevelRule rule)
        {
            var found = FindIn(parts, changed, rules.Where(one => one.IsForNotes)).ToList();
            return rule.IsForNotes ? found : [.. found, .. FindIn(parts, null, [rule])];
        }
    }

    // What somebody has said is meant is left out. A rule that fails is too: level-check says why.
    private static IEnumerable<LevelFinding> FindIn(LevelRuleParts parts, IReadOnlyCollection<StableId>? changed, IEnumerable<ILevelRule> rules)
    {
        foreach (var rule in rules)
        {
            List<LevelFinding> found = [];
            try
            {
                found = [.. rule.Check(new LevelRuleContext(parts, rule.Settings.ToDictionary(setting => setting.Name, setting => setting.Default), changed))];
            }
            catch (Exception)
            {
                // As above.
            }

            foreach (var finding in found.Where(finding => !parts.Document.IsAccepted(finding.Code, finding.About)))
            {
                yield return finding with { Rule = rule.Name };
            }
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

    // A copy of the level in which repairs are tried, one after the other, and taken back.
    private sealed class Trial
    {
        private readonly ILevelEditor _editor;
        private readonly LevelSession _session;

        public Trial(LevelDocument document, ILevelEditor editor)
        {
            var copy = document.Copy();
            (_editor, _session, Parts) = (editor, copy.OpenSession("check", LevelUserKind.Agent), new LevelRuleParts(copy));
        }

        public LevelRuleParts Parts
        {
            get;
        }

        public bool Works(LevelRepair repair, LevelFinding finding, Func<IReadOnlySet<StableId>, List<LevelFinding>> look)
        {
            if (!_editor.ExecuteJson(_session, repair.Operations).Ok || _session.History.Undo.Count == 0)
            {
                return false;
            }

            // Only near what it has changed, before and after.
            var step = _session.History.Undo[^1];
            var changed = Follow([.. step.Changes.Select(change => change.EntityId), .. finding.About]);
            var after = look(changed);
            _editor.Undo(_session);
            _session.History.Redo.Clear();
            var before = look(Follow(changed));
            return !after.Exists(finding.IsSameAs) && after.TrueForAll(one => before.Exists(one.IsSameAs));
        }

        private IReadOnlySet<StableId> Follow(IReadOnlyCollection<StableId> changed)
        {
            var affected = Parts.AffectedBy(changed);
            Parts.Remove(affected);
            Parts.Add(affected);
            return affected;
        }
    }

    private List<ILevelRule> Rules()
    {
        return packet.GetInstances<ILevelRule>().OrderBy(rule => rule.Name, StringComparer.Ordinal).ToList();
    }
}
