//
// Machines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Modularity;

namespace Fluint.Machines.Engine;

/// <summary>Keeps one <see cref="MachineRun" /> per open level.</summary>
public sealed class Machines(ILevelRunner runner, ILevelQueries? queries = null, IRoundEdges? edges = null, IMatter? matter = null, IAirflow? airflow = null) : IMachines, IModuleUser
{
    private readonly ConditionalWeakTable<LevelDocument, MachineRun> _runs = [];

    public MachineReport Inspect(LevelDocument document)
    {
        var run = Present(document);
        var motion = document.Motion;
        var (freedom, problems) = run.Plan.Findings ??= Look(document, run.Plan);
        var speeds = SpeedsOf(run);
        if (run.Plan.Standing is not { } standing || standing.Revision != document.ContentRevision)
        {
            run.Plan.Standing = standing = (document.ContentRevision, [.. StandCheck.Look(document, run.Plan, queries)]);
        }

        return new MachineReport(motion.State, motion.Time, run.Plan.Parts.Count, freedom, [.. run.Plan.Joints.Select(joint => Reading(run, joint, speeds))], [.. problems, .. standing.Problems, .. run.TooFast()])
        {
            Message = motion.Message,
            Free = run.Plan.Mechanisms.Count(mechanism => mechanism.Base != null),
            Awake = run.AwakeMachines
        };
    }

    public JointReading Read(LevelDocument document, StableId joint)
    {
        var run = Present(document);
        var found = Find(document, run, joint);
        return Reading(run, found, SpeedsOf(run, found.Mechanism));
    }

    // ---------------------------------------------------------------------------------------------------------
    // For the runner
    // ---------------------------------------------------------------------------------------------------------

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
        return RunOf(document).CanMove();
    }

    public string? Step(LevelDocument document, long step)
    {
        return RunOf(document).Advance(step);
    }

    public string? StepTogether(LevelDocument document, Touching touching)
    {
        return RunOf(document).StepTogether(touching);
    }

    public string? Finish(LevelDocument document, long step)
    {
        return RunOf(document).Finish(step);
    }

    public void Show(LevelDocument document)
    {
        RunOf(document).Show();
    }

    public void End(LevelDocument document)
    {
        RunOf(document).End();
    }

    public void AirOn(LevelDocument document, ICollection<AirTouch> touches)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(touches);
        RunOf(document).AirOn(touches);
    }

    /// <inheritdoc />
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        if (leaving.Any(module => module is IAirflow))
        {
            foreach (var (_, run) in _runs)
            {
                run.ForgetAir();
            }
        }

        return new Nothing();
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand and by code
    // ---------------------------------------------------------------------------------------------------------

    public void SetSpeed(LevelDocument document, StableId joint, double? speed)
    {
        var run = Present(document);
        var found = Find(document, run, joint);
        MachineRun.CheckSpeed(found, speed);
        Ready(document);
        run.SetSpeed(found, speed);
        Told(document, run);
    }

    public void SetPlace(LevelDocument document, StableId joint, double? place)
    {
        var run = Present(document);
        var found = Find(document, run, joint);
        MachineRun.CheckValue(found, place ?? 0);
        Ready(document);
        run.SetPlace(found, place);
        Told(document, run);
    }

    public void SetFriction(LevelDocument document, StableId joint, double? friction)
    {
        var run = Present(document);
        var found = Find(document, run, joint);
        MachineRun.CheckFriction(found, friction);
        Ready(document);
        run.SetFriction(found, friction);
        Told(document, run);
    }

    public MoveResult Drive(LevelDocument document, StableId joint, double value)
    {
        var run = Present(document);
        var found = Find(document, run, joint);
        MachineRun.CheckValue(found, value);
        TakeInHand(document);
        var result = run.Drive(found, value);
        Placed(document, run);
        return result;
    }

    public MoveResult Drag(LevelDocument document, Entity entity, Vector3 point, Vector3 target)
    {
        var run = Present(document);
        runner.Begin(document);
        if (document.Motion.PartOf(entity) is not { IsLoose: false } part)
        {
            return new MoveResult(false, $"{document.NameOf(entity)} does not move, because no joint moves it.");
        }

        TakeInHand(document);
        var result = run.Drag(part, point, target);
        Placed(document, run);
        return result;
    }

    public IReadOnlyList<PartOverlap> Overlaps(LevelDocument document, CancellationToken stop = default)
    {
        return queries == null ? [] : OverlapCheck.Look(document, Present(document).Plan, queries, stop);
    }

    private void TakeInHand(LevelDocument document)
    {
        runner.Begin(document);
        runner.Pause(document);
    }

    // Scripts tell motors something many times in a second, in the middle of a step. There the level has begun long ago.
    private void Ready(LevelDocument document)
    {
        if (!document.Motion.IsInStep)
        {
            runner.Begin(document);
        }
    }

    // A motor that is told something has not moved anything yet, and a step shows what it does at its end.
    private static void Told(LevelDocument document, MachineRun run)
    {
        if (!document.Motion.IsInStep)
        {
            Placed(document, run);
        }
    }

    // No time has gone by, so nothing has a speed from it.
    private static void Placed(LevelDocument document, MachineRun run)
    {
        run.Place();
        run.Show();
        document.Motion.BeginStep();
        document.Motion.Show(document.Motion.Step);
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
            foreach (var (message, names, joints) in locked)
            {
                var own = plan.Joints.Where(joint => joint.Mechanism == mechanism && (joint.Used is { } used && joints.Contains(used) || names.Contains(joint.Name))).ToList();
                problems.Add(new MachineProblem("locked", message, [.. own.Select(joint => joint.Id)])
                {
                    Part = own.FirstOrDefault()?.Joint.Part ?? StableId.None,
                    Short = Says.That("locked", "{0} cannot move.", MachinePlan.List(own.Where(joint => joint.Joint.Carries).Select(joint => LocalText.Called(joint.PartName)).Distinct())),
                    Reason = Says.That("locked.why", "These hold each other: {0}.", MachinePlan.List(names.Select(LocalText.Called)))
                });
            }
        }

        foreach (var (part, link, mechanism) in plan.Parts.Where(part => plan.Weighed.Contains(part.Mechanism) && plan.WeightOf(part.Link).Kilograms <= 0))
        {
            var own = plan.Joints.Where(joint => joint.Mechanism == mechanism && joint.Used is { } used && used.Part == link).ToList();
            var name = own.FirstOrDefault()?.PartName ?? NameOf(part);
            problems.Add(new MachineProblem("no_weight", $"{name} is open or as thin as nothing, so it has no weight in a machine that feels its weight.", [.. own.Select(joint => joint.Id)])
            {
                Part = own.FirstOrDefault()?.Joint.Part ?? part.Id, Short = Says.That("no_weight", "{0} has no weight.", LocalText.Called(name)), Reason = Says.That("no_weight.why", "It is open or as thin as nothing.")
            });
        }

        problems.AddRange(CamCheck.Look(plan));
        if (edges != null)
        {
            problems.AddRange(GearCheck.Look(document, plan, edges));
        }

        return (freedom, problems);

        // What carries a machine has no joint that names it.
        string NameOf(MovingPart part)
        {
            return document.Registry.TryGetEntity(part.Id, out var entity) ? document.NameOf(entity) : "Something";
        }
    }

    private MachineRun Present(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!document.Motion.IsInStep)
        {
            runner.Update(document);
        }

        return RunOf(document);
    }

    private MachineRun RunOf(LevelDocument document)
    {
        return _runs.GetValue(document, key => new MachineRun(key, matter, airflow));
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
            speeds.Add(mechanism, run.SpeedsNow(mechanism));
        }

        return speeds;
    }

    private static JointReading Reading(MachineRun run, PlannedJoint joint, Dictionary<Mechanism, double[]> speeds)
    {
        var state = run.StateOf(joint);
        var isMovable = joint.Joint.Kind is JointKind.Hinge or JointKind.Slider;
        var (value, speed) = joint.Joint.Kind == JointKind.Slider ? (1.0, 1.0) : (180 / Math.PI, 60 / Math.Tau);
        var now = joint is { Used: { } used, Mechanism: { } mechanism } && speeds.TryGetValue(mechanism, out var own) ? mechanism.SpeedOf(used, own) : 0;
        return new JointReading(joint.Id, joint.Name, joint.Joint.Kind, joint.PartName, joint.Joint.On.IsNone ? null : joint.OnName,
            isMovable ? state.Value * value : null, isMovable ? now * speed : null, (state.IsSet ? state.Speed : joint.Motor) * speed)
        {
            FeelsWeight = joint.Mechanism is { } its && run.Plan.Weighed.Contains(its),
            GoesTo = (run.IsStopped ? joint.To : state.To) * value, Friction = (state.Friction ?? joint.Friction) is > 0 and var friction ? friction : null,
            Strongest = joint.Strongest > 0 ? joint.Strongest : null,
            MotorForce = state is { Forces: { } forces, Speed: not null } ? forces.Motor : null,
            MostMotorForce = state is { Forces: { } most, Speed: not null } ? most.Most : null,
            LetsGo = joint.LetsGo > 0 ? joint.LetsGo * speed : null,
            HasLetGo = state.HasLetGo,
            SpringForce = joint.Stiffness > 0 && state.Forces != null ? joint.Stiffness * (joint.Relaxed - state.Value) : null,
            PartsOfStep = run.PartsOfStep(joint),
            ForceUnit = !isMovable ? null : joint.Joint.Kind == JointKind.Slider ? "N" : "N·m",
            Gap = joint.Cam == null || run.IsStopped ? null : state.Forces?.Gap ?? 0,
            LoadInNewtons = state.Forces?.Load
        };
    }

    // The shapes are asked for again when they are needed, so nothing has to go on after a swap.
    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
