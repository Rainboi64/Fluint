//
// LooseThings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Bodies;

/// <summary>Keeps one <see cref="LooseRun" /> per open level.</summary>
public sealed class LooseThings(ILevelRunner runner, IMatter matter, ISolidSplitter? splitter = null, ISolidTriangulator? triangulator = null, IMachines? machines = null) : ILooseThings, IDisposable
{
    private readonly ConditionalWeakTable<LevelDocument, LooseRun> _runs = [];
    private readonly ConvexParts _forms = new(splitter);

    public LooseReport Inspect(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        runner.Update(document);
        var (run, motion) = (RunOf(document), document.Motion);
        if (motion.State == MotionState.Stopped)
        {
            return new LooseReport(run.Plan.Things.Count, 0, run.Plan.Problems);
        }

        // Of the parts those that scripts have not taken out of the level, and all that scripts have made loose.
        var looks = motion.Things.Where(thing => thing is { IsOnlyLook: true, Owner: not null }).Select(thing => thing.Owner!.Value).ToHashSet();
        var parts = motion.Parts.Where(part => part.IsLoose && !part.Objects.All(entity => motion.IsCovered(entity) && !looks.Contains(entity))).ToList();
        var things = motion.Things.Where(thing => thing.IsLoose).GroupBy(thing => thing.FallsWith).ToList();
        return new LooseReport(parts.Count + things.Count, parts.Count(part => !part.IsAsleep) + things.Count(piece => !piece.First().IsAsleep), [.. run.Plan.Problems, .. run.Problems]);
    }

    public string? Update(LevelDocument document)
    {
        return RunOf(document).Update();
    }

    public IReadOnlyList<MovingPart> Begin(LevelDocument document)
    {
        return RunOf(document).Begin();
    }

    public bool CanMove(LevelDocument document)
    {
        return RunOf(document).CanMove;
    }

    public string? Step(LevelDocument document, long step)
    {
        return RunOf(document).Step();
    }

    public void Show(LevelDocument document)
    {
        RunOf(document).Show();
    }

    public void End(LevelDocument document)
    {
        RunOf(document).End();
    }

    public bool Hold(LevelDocument document, Entity entity, Vector3 point, Vector3 target)
    {
        ArgumentNullException.ThrowIfNull(document);
        runner.Update(document);
        return document.Motion.PartOf(entity) is { IsLoose: true } part && RunOf(document).Hold(part, point, target);
    }

    public void LetGo(LevelDocument document)
    {
        RunOf(document).LetGo();
    }

    public void Dispose()
    {
        foreach (var (_, run) in _runs)
        {
            run.Dispose();
        }
    }

    private LooseRun RunOf(LevelDocument document)
    {
        return _runs.GetValue(document, key => new LooseRun(key, _forms, triangulator, matter, machines));
    }
}
