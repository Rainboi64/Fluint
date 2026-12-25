//
// MachineRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

public sealed class MachineRule(IMachines machines) : ILevelRule
{
    public string Name => "machine";

    public string Description =>
        "Joints that do not work: a part that is gone, parts that hold each other so that nothing can move, gears whose distance or teeth do not fit, a cam that cannot reach what rides on it, or something that rides on a cam and that nothing brings back. Not noticed: parts that run into each other while the machine moves (machine-check does that).";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var document = context.Document;
        foreach (var problem in machines.Inspect(document).Problems)
        {
            var joints = problem.Joints.Select(id => document.Registry.TryGetEntity(id, out var entity) ? entity : default).Where(entity => !entity.IsNull).ToList();
            yield return new LevelFinding(problem.Message, [.. joints.Select(document.NameOf)], joints.Count > 0 ? document.PoseOf(joints[0]).Position : null);
        }
    }
}
