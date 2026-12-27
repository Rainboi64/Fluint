//
// LevelChecker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Checks;

/// <summary>Finds the rules of all modules and runs them.</summary>
public sealed class LevelChecker(ModulePacket packet, ILevelEditor? editor = null) : ILevelChecker
{
    // How many objects are taken in together. They are then compared with all that came before.
    private const int AtOnce = 64;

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
                foreach (var finding in rule.Check(new LevelRuleContext(parts, values)).OfType<LevelFinding>().ToList())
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
        problems.Work ??= LookAtAll(problems).GetEnumerator();
        var pace = new Pace();
        while (problems.Work.MoveNext())
        {
            if (pace.IsOver)
            {
                return true;
            }
        }

        problems.Work = null;
        return false;
    }

    private IEnumerable<object?> LookAtAll(LevelProblems problems)
    {
        while (problems.Waiting > 0)
        {
            var next = problems.Next(AtOnce);
            foreach (var _ in problems.Parts.Adding(next))
            {
                yield return null;
            }

            foreach (var finding in FindIn(problems.Parts, next, Rules().Where(rule => rule.IsForNotes)))
            {
                if (finding?.Short != null)
                {
                    problems.Add(finding);
                }

                yield return null;
            }
        }

        // What can be repaired comes first: whoever goes from one to the next gets rid of those quickly.
        var able = packet.GetInstances<ILevelRepair>().SelectMany(repair => repair.Codes).ToHashSet();
        problems.Finish(finding => finding.IsOftenMeant ? 2 : able.Contains(finding.Code) ? 0 : 1);
    }

    public Steps<IReadOnlyList<IReadOnlyList<LevelRepair>>> BeginRepairs(LevelDocument document, IReadOnlyList<LevelFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(findings);
        return new Steps<IReadOnlyList<IReadOnlyList<LevelRepair>>>(Offers(document, findings));
    }

    private IEnumerable<IReadOnlyList<IReadOnlyList<LevelRepair>>?> Offers(LevelDocument document, IReadOnlyList<LevelFinding> findings)
    {
        var known = editor == null ? [] : packet.GetInstances<ILevelRepair>().OrderBy(repair => repair.GetType().FullName, StringComparer.Ordinal).ToList();
        var rules = Rules();
        var all = new List<IReadOnlyList<LevelRepair>>();
        var pace = new Pace();
        Trial? trial = null; // Only when there is something to try.
        foreach (var finding in findings)
        {
            var offered = new List<LevelRepair>();
            all.Add(offered);
            if (finding.Code.Length == 0 || rules.Find(rule => rule.Name == finding.Rule) is not { } own)
            {
                continue;
            }

            foreach (var repair in known.Where(one => one.Codes.Contains(finding.Code)).SelectMany(one => FoundBy(one, document, finding)))
            {
                if (offered.Exists(other => other.Id == repair.Id))
                {
                    continue;
                }

                trial ??= new Trial(document, editor!);
                using var work = trial.Try(repair, finding, own, rules).GetEnumerator();
                for (var isMore = true; isMore;)
                {
                    try
                    {
                        isMore = work.MoveNext();
                        if (isMore && work.Current == true)
                        {
                            offered.Add(repair);
                        }
                    }
                    catch (Exception)
                    {
                        // Something of another module failed. Then the button would fail too, and the copy may be damaged.
                        (trial, isMore) = (null, false);
                    }

                    if (pace.IsOver)
                    {
                        yield return null;
                        pace.Begin();
                    }
                }
            }
        }

        yield return all;
    }

    // What somebody has said is meant is left out. A rule that fails is too: level-check says why. A null is a pause.
    private static IEnumerable<LevelFinding?> FindIn(LevelRuleParts parts, IReadOnlyCollection<StableId>? changed, IEnumerable<ILevelRule> rules)
    {
        foreach (var rule in rules)
        {
            IEnumerator<LevelFinding?>? found = null;
            while (Next(out var finding))
            {
                yield return finding == null || parts.Document.IsAccepted(finding.Code, finding.About) ? null : finding with { Rule = rule.Name };
            }

            bool Next(out LevelFinding? finding)
            {
                finding = null;
                try
                {
                    found ??= rule.Check(new LevelRuleContext(parts, rule.Settings.ToDictionary(setting => setting.Name, setting => setting.Default), changed)).GetEnumerator();
                    if (found.MoveNext())
                    {
                        finding = found.Current;
                        return true;
                    }
                }
                catch (Exception)
                {
                    // As above.
                }

                return false;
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
    private sealed class Trial(LevelDocument document, ILevelEditor editor)
    {
        private LevelRuleParts? _parts;
        private LevelSession? _session;

        /// <summary>At the end whether the repair works. Before that only pauses.</summary>
        public IEnumerable<bool?> Try(LevelRepair repair, LevelFinding finding, ILevelRule own, IReadOnlyList<ILevelRule> rules)
        {
            if (_session == null)
            {
                var follower = new LevelFollower(document);
                while (!follower.Read(TimeSpan.FromMilliseconds(2)))
                {
                    yield return null;
                }

                var copy = follower.NewCopy();
                foreach (var _ in follower.Take().Telling(copy))
                {
                    yield return null;
                }

                copy.Prefabs.SeenDocument = copy.Revision; // They are as they were, so nobody has to read files.
                var parts = new LevelRuleParts(copy, true);
                foreach (var _ in parts.Adding([.. copy.Objects().Select(copy.IdOf)]))
                {
                    yield return null;
                }

                (_parts, _session) = (parts, copy.OpenSession("check", LevelUserKind.Agent));
            }

            if (!editor.ExecuteJson(_session, repair.Operations).Ok || _session.History.Undo.Count == 0)
            {
                yield return false;
                yield break;
            }

            yield return null;
            // Only near what it has changed, before and after.
            var changed = _parts!.AffectedBy([.. _session.History.Undo[^1].Changes.Select(change => change.EntityId), .. finding.About]);
            var after = new List<LevelFinding>();
            foreach (var one in Look(changed))
            {
                after.AddRange(one == null ? [] : [one]);
                yield return null;
            }

            editor.Undo(_session);
            _session.History.Redo.Clear();
            yield return null;
            var before = new List<LevelFinding>();
            foreach (var one in Look(_parts.AffectedBy(changed)))
            {
                before.AddRange(one == null ? [] : [one]);
                yield return null;
            }

            // What is often meant is only counted, so it is no reason to keep a repair back.
            yield return !after.Exists(finding.IsSameAs) && after.TrueForAll(one => one.IsOftenMeant || before.Exists(one.IsSameAs));
            yield break;

            // Its own rule, and what else would show a note.
            IEnumerable<LevelFinding?> Look(IReadOnlySet<StableId> affected)
            {
                _parts.Remove(affected);
                foreach (var _ in _parts.Adding(affected))
                {
                    yield return null;
                }

                foreach (var one in FindIn(_parts, affected, rules.Where(rule => rule.IsForNotes)).Concat(own.IsForNotes ? [] : FindIn(_parts, null, [own])))
                {
                    yield return one;
                }
            }
        }
    }

    private List<ILevelRule> Rules()
    {
        return packet.GetInstances<ILevelRule>().OrderBy(rule => rule.Name, StringComparer.Ordinal).ToList();
    }
}
