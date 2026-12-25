//
// ScriptRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

public sealed class ScriptRule(ILevelScripts scripts) : ILevelRule
{
    public string Name => "script";

    public string Description =>
        "Scripts on objects and in copies of prefabs that cannot run: a missing file, a mistake in it, or a setting that it does not have. Not noticed: whether they do what they should (machine-run shows that).";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var document = context.Document;
        // A thousand copies of a door with one mistake in its script are one finding.
        foreach (var same in scripts.Inspect(document).Actors.SelectMany(actor => actor.Problems.Where(problem => problem.IsError).Select(problem => (actor, problem)))
                     .GroupBy(one => (one.actor.Script, one.problem.Box, one.problem.Message)))
        {
            var objects = same.Select(one => one.actor.Object).Distinct().Where(id => document.Registry.TryGetEntity(id, out _)).ToList();
            document.Registry.TryGetEntity(objects.FirstOrDefault(), out var first);
            yield return new LevelFinding($"{same.Key.Script} on {same.First().actor.Name} cannot run: {(same.Key.Box.Length > 0 ? $"{same.Key.Box}: " : "")}{same.Key.Message}",
                [.. objects.Select(id => document.Registry.TryGetEntity(id, out var entity) ? document.NameOf(entity) : "")], objects.Count > 0 ? document.BoundsOf(first)?.Center : null);
        }
    }
}
