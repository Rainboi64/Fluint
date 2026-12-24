//
// Machines.cs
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

namespace Fluint.Machines.Engine;

/// <summary>Keeps one <see cref="MachineRun" /> per open level.</summary>
public sealed class Machines(ILevelQueries? queries = null, IRoundEdges? edges = null) : IMachines
{
    private readonly ConditionalWeakTable<LevelDocument, MachineRun> _runs = [];

    public MachineReport Inspect(LevelDocument document)
    {
        var run = Present(document);
        var motion = document.Motion;
        var (freedom, problems) = run.Plan.Findings ??= Look(document, run.Plan);
        var speeds = SpeedsOf(run);
        return new MachineReport(motion.State, motion.Time, run.Plan.Parts.Count, freedom, [.. run.Plan.Joints.Select(joint => Reading(document, joint, speeds))], problems)
        {
            Message = motion.Message
        };
    }

    public JointReading Read(LevelDocument document, StableId joint)
    {
        var run = Present(document);
        var found = Find(document, run, joint);
        return Reading(document, found, SpeedsOf(run, found.Mechanism));
    }

    public void Play(LevelDocument document)
    {
        Present(document).Play();
    }

    public void Pause(LevelDocument document)
    {
        Present(document).Pause();
    }

    public void Stop(LevelDocument document)
    {
        Present(document).Stop();
    }

    public void Follow(LevelDocument document)
    {
        // Nearly every level has no machine that runs, and this is asked before every picture.
        if (document.Motion.State != MotionState.Stopped)
        {
            Present(document).Follow();
        }
    }

    public void RunTo(LevelDocument document, double seconds)
    {
        Present(document).RunTo(seconds);
    }

    public void SetSpeed(LevelDocument document, StableId joint, double? speed)
    {
        var run = Present(document);
        run.SetSpeed(Find(document, run, joint), speed);
    }

    public MoveResult Drive(LevelDocument document, StableId joint, double value)
    {
        var run = Present(document);
        return run.Drive(Find(document, run, joint), value);
    }

    public MoveResult Drag(LevelDocument document, Entity entity, Vector3 point, Vector3 target)
    {
        return Present(document).Drag(entity, point, target);
    }

    public IReadOnlyList<PartOverlap> Overlaps(LevelDocument document)
    {
        return queries == null ? [] : OverlapCheck.Look(document, Present(document).Plan, queries);
    }

    // What is wrong with the machine as it is in the level. So it is found once for each plan and not again while the machine runs.
    private (int Freedom, IReadOnlyList<MachineProblem> Problems) Look(LevelDocument document, MachinePlan plan)
    {
        List<MachineProblem> problems = [.. plan.Problems];
        var freedom = 0;
        foreach (var mechanism in plan.Mechanisms)
        {
            var (free, locked) = Diagnosis.Look(mechanism);
            freedom = free < 0 || freedom < 0 ? -1 : freedom + free;
            problems.AddRange(locked.Select(one => new MachineProblem("locked", one.Message,
                [.. plan.Joints.Where(joint => joint.Used is { } used && one.Joints.Contains(used)).Select(joint => joint.Id)])));
        }

        if (edges != null)
        {
            problems.AddRange(GearCheck.Look(document, plan, edges));
        }

        return (freedom, problems);
    }

    private MachineRun Present(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var run = _runs.GetValue(document, static key => new MachineRun(key));
        run.Update();
        return run;
    }

    private static PlannedJoint Find(LevelDocument document, MachineRun run, StableId id)
    {
        return run.Plan.ById.GetValueOrDefault(id)
               ?? throw new LevelEditException("not_a_joint", $"{(document.Registry.TryGetEntity(id, out var entity) ? document.NameOf(entity) : id.ToString())} is not a joint.",
                   run.Plan.Joints.Count == 0 ? "This level has no joints. create_joint makes one." : $"The joints are {MachinePlan.List(run.Plan.Joints.Select(joint => joint.Name))}.");
    }

    private static Dictionary<Mechanism, double[]> SpeedsOf(MachineRun run, Mechanism? only = null)
    {
        var speeds = new Dictionary<Mechanism, double[]>();
        foreach (var mechanism in run.Plan.Mechanisms.Where(mechanism => only == null || mechanism == only))
        {
            var own = new double[mechanism.Ways.Length];
            mechanism.Speeds(run.SpeedsNow(mechanism), own);
            speeds.Add(mechanism, own);
        }

        return speeds;
    }

    private static JointReading Reading(LevelDocument document, PlannedJoint joint, Dictionary<Mechanism, double[]> speeds)
    {
        var state = document.Motion.Joints.GetValueOrDefault(joint.Id);
        var isMovable = joint.Joint.Kind is JointKind.Hinge or JointKind.Slider;
        var (value, speed) = joint.Joint.Kind == JointKind.Slider ? (1.0, 1.0) : (180 / Math.PI, 60 / Math.Tau);
        var now = joint is { Used: { } used, Mechanism: { } mechanism } && speeds.TryGetValue(mechanism, out var own) ? mechanism.SpeedOf(used, own) : 0;
        return new JointReading(joint.Id, joint.Name, joint.Joint.Kind, joint.PartName, joint.Joint.On.IsNone ? null : joint.OnName,
            isMovable ? state.Value * value : null, isMovable ? now * speed : null, (state.IsSet ? state.Speed : joint.Motor) * speed);
    }
}
