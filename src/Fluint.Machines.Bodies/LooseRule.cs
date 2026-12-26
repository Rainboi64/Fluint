//
// LooseRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

public sealed class LooseRule(ILooseThings things) : ILevelRule
{
    public string Name => "loose";

    public string Description =>
        "Things that are marked as loose and cannot fall as they should: without an inside, too jagged, or holding a joint. Not noticed: whether something falls over (machine-run does that).";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public bool IsForNotes(LevelDocument document)
    {
        foreach (var _ in document.Registry.View<Loose>())
        {
            return true;
        }

        return false;
    }

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        var document = context.Document;
        foreach (var problem in things.Inspect(document).Problems)
        {
            var isThere = document.Registry.TryGetEntity(problem.Thing, out var entity);
            yield return new LevelFinding(problem.Message, isThere ? [document.NameOf(entity)] : [], isThere ? document.BoundsOf(entity)?.Center : null)
            {
                Code = problem.Code, About = [problem.Thing], Short = problem.Short, Reason = problem.Reason
            };
        }
    }
}
