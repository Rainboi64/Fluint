//
// ActorRun.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>All scripts on the objects of one level that plays.</summary>
/// <remarks>
///     In every step all that have something to do calculate, each only from how everything was before, so they can do that on many cores. Then what they want is carried
///     out one after the other, always in the same order.
/// </remarks>
internal sealed class ActorRun : IDisposable
{
    // With fewer than this it is faster to do it alone than to wake others.
    private const int Together = 16;

    // A beat that is much shorter than a step. More often in one step nobody could see it.
    private const int MostRounds = 256;

    private readonly List<Actor> _actors = [];
    private readonly Dictionary<string, Rules> _rules = new(StringComparer.Ordinal);
    private readonly LevelDocument _document;
    private readonly IFlowGridFactory _grids;
    private readonly Dictionary<string, ScriptJoint?> _joints = new(StringComparer.Ordinal);
    private readonly Lock _jointsGate = new();
    private readonly FlowLimits _limits;
    private readonly IMachines? _machines;
    private readonly List<ScriptSignal> _news = [];
    private readonly IFlowScheduler _scheduler;
    private readonly ScriptFinder _scripts;
    private readonly IFlowStage _stage;
    private CancellationTokenSource _cancel = new();
    private long _files;
    private long _now;
    private long _revision;

    public ActorRun(LevelDocument document, IFlowStage stage, ScriptFinder scripts, IFlowScheduler scheduler, IFlowGridFactory grids, IMachines? machines, long files)
    {
        (_document, _stage, _scripts, _scheduler, _grids, _machines, _files) = (document, stage, scripts, scheduler, grids, machines, files);
        _limits = scripts.LimitsOf(null);
        _revision = document.ContentRevision;
        AddNew();
    }

    public IReadOnlyList<MovingPart> Begin()
    {
        return [.. _actors.Where(actor => actor.Who is { Copies.IsEmpty: true }).SelectMany(actor => _stage.Move(actor.Who!.Number))];
    }

    /// <exception cref="LevelEditException">A script has errors.</exception>
    public bool CanMove()
    {
        foreach (var actor in _actors)
        {
            if (actor.Error is { } problem)
            {
                throw new LevelEditException("script_errors", $"{Title(actor)} cannot run: {(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message}", problem.Hint);
            }
        }

        return _actors.Count > 0;
    }

    public IReadOnlyList<ActorStatus> Describe(bool plays)
    {
        return
        [
            .. _actors.Select(actor => new ActorStatus(actor.Who?.Owner is { } owner ? _document.IdOf(owner) : StableId.None, actor.Who?.Name ?? "", actor.Path, actor.Settings, actor.Problems,
                plays && actor.Simulation is { } simulation ? simulation.Variables(true) : []))
        ];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Who there is
    // ---------------------------------------------------------------------------------------------------------

    private void AddNew()
    {
        foreach (var who in _stage.TakeNew())
        {
            Add(who);
        }
    }

    private void Add(StageActor who)
    {
        who.Source.Registry.TryGet<ObjectScripts>(who.Entity, out var scripts);
        for (var i = 0; i < scripts.Items.Length; i++)
        {
            _actors.Add(Create(who, i, scripts.Items[i].Path, script => GivenSettings.Of(who, scripts.Items[i], script), scripts.Items[i].Settings));
        }
    }

    private Actor Create(StageActor? who, int index, string path, Func<ScriptDocument, PropertyMap> settingsFor, PropertyMap own)
    {
        var actor = new Actor(this, who, index, path) { Born = _now };
        var rules = RulesOf(path);
        actor.Settings = own;
        if (rules.Document is { } document)
        {
            try
            {
                actor.Settings = settingsFor(document);
                GivenSettings.Check(path, actor.Settings, document);
                foreach (var prefab in rules.Prefabs.Concat(ScriptSource.PrefabsAmong(actor.Settings)))
                {
                    _stage.Know(prefab);
                }
            }
            catch (LevelEditException exception)
            {
                actor.Fault = new FlowProblem("", exception.Message, exception.Hint);
            }
        }

        if (rules.Program is not { } program || actor.Error != null)
        {
            return actor;
        }

        var hasGrid = program.Script.Grid != null;
        actor.Simulation = new ScriptSimulation(_stage.From(who?.Copies ?? []), hasGrid ? _grids.Create(program.Script.Grid!) : null, FlowDice.Mix(FlowDice.Mix((ulong)index, path), who?.Name ?? ""), actor.Settings, _limits,
            _scheduler, hasGrid ? _limits.CoresFor(null) : 1, _cancel.Token) { Home = actor };
        actor.Simulation.Use(program);
        return actor;
    }

    private Rules RulesOf(string path)
    {
        if (!_rules.TryGetValue(path, out var rules))
        {
            _rules.Add(path, rules = Read(path));
        }

        return rules;
    }

    private Rules Read(string path)
    {
        try
        {
            return Compile(path, _scripts.Load(path));
        }
        catch (LevelEditException exception)
        {
            return new Rules(null, null, [], [new FlowProblem("", exception.Message, exception.Hint)]);
        }
    }

    private Rules Compile(string path, ScriptDocument document)
    {
        var read = new Dictionary<string, ScriptDocument>(StringComparer.Ordinal);
        var program = _scripts.Compile(path, document, _limits, read, out var problems);
        if (program != null && (program.Events.Count == 0 || program.Events.Any(one => one.Event.Grows.Length > 0)))
        {
            problems =
            [
                program.Events.Count == 0 ? new FlowProblem("", "Nothing starts it.", "It needs an event, such as \"start\", \"beat\" or \"when\".")
                    : new FlowProblem("", "It grows a living thing.", "Put one into the level with the operation grow of level-edit."),
                .. problems
            ];
            program = null;
        }

        return new Rules(document, program, ScriptSource.PrefabsIn(read.Values.Prepend(document)), problems);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Time
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Does everything that happens until this step.</summary>
    /// <returns>Why time cannot go on, or null.</returns>
    public string? Step(long step)
    {
        if (_actors.Find(actor => actor.Error != null) is { } broken)
        {
            return Say(broken, broken.Error!);
        }

        if (_cancel.IsCancellationRequested)
        {
            // It took too long before, and the file was changed since.
            _cancel.Dispose();
            _cancel = new CancellationTokenSource();
            foreach (var actor in _actors)
            {
                actor.Simulation!.Stopping = _cancel.Token;
            }
        }

        _cancel.CancelAfter(TimeSpan.FromSeconds(_limits.SecondsPerTick));
        try
        {
            lock (_jointsGate)
            {
                _joints.Clear();
            }

            _stage.Follow();
            var before = _now;
            NoticeTouches();
            Deliver(before);
            _now = (long)Math.Round(step * LevelMotion.TimeStep * 1e6);
            for (var round = 0; round < MostRounds; round++)
            {
                var due = _actors.FindAll(actor => actor.Next <= _now);
                if (due.Count == 0)
                {
                    break;
                }

                do
                {
                    Calculate(due);
                    if (due.Find(actor => actor.Fault != null) is { } failed)
                    {
                        return Say(failed, failed.Fault!);
                    }

                    foreach (var actor in due)
                    {
                        // One before it may have taken its object away.
                        if (!actor.Try(simulation => simulation.Finish()))
                        {
                            return Say(actor, actor.Fault!);
                        }
                    }

                    due = due.FindAll(actor => actor.Simulation!.HasMore);
                } while (due.Count > 0);

                _actors.RemoveAll(actor => actor.IsGone);
                AddNew();
                if (_actors.Find(actor => actor.Error != null) is { } wrong)
                {
                    return Say(wrong, wrong.Error!);
                }
            }

            // Now and not only when somebody looks, because what is loose meets it in this step.
            _stage.Show();
            return null;
        }
        finally
        {
            _cancel.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    private void Calculate(List<Actor> due)
    {
        // One with a grid shares its own work.
        var small = due.FindAll(actor => actor.Simulation!.Grid == null);
        var parts = (small.Count + Together - 1) / Together;
        _scheduler.Run(parts, parts < 2 ? 1 : _limits.CoresFor(null), (part, _) =>
        {
            for (var i = part * Together; i < Math.Min(small.Count, (part + 1) * Together); i++)
            {
                small[i].Try(simulation => simulation.Calculate());
            }
        });
        foreach (var actor in due.Where(actor => actor.Simulation!.Grid != null))
        {
            actor.Try(simulation => simulation.Calculate());
        }
    }

    public void Show()
    {
        _stage.Show();
    }

    // ---------------------------------------------------------------------------------------------------------
    // What they say to each other
    // ---------------------------------------------------------------------------------------------------------

    /// <exception cref="LevelEditException">Nobody is there.</exception>
    public void Tell(ScriptSignal signal, StableId? to)
    {
        if (to is { } id)
        {
            var number = _stage.NumberOf(id);
            signal = signal with { To = number >= 0 ? new ScriptBlock(number) : throw new LevelEditException("no_listener", "No script is on this object or in it.", "script-objects lists them all.") };
        }

        _news.Add(signal);
    }

    /// <summary>What one of the scripts did last. The others write nothing down.</summary>
    public ScriptTrace? Watch(string path, StableId on, ScriptWatch watch)
    {
        var number = _stage.NumberOf(on);
        var all = _actors.FindAll(actor => actor.Simulation != null && string.Equals(actor.Path, path, StringComparison.OrdinalIgnoreCase));
        var one = all.Find(actor => number >= 0 && actor.Who is { } who && (who.Number == number || who.Copies.Contains(number))) ?? all.FirstOrDefault();
        return one == null ? null : (one.Simulation!.Tracer ??= new ScriptTracer()).Look(watch);
    }

    public void Hold(string path, PropertyMap settings, ScriptSignal signal)
    {
        var actor = _actors.Find(actor => actor.Who == null && actor.Path == path && actor.Settings.Equals(settings));
        if (actor == null)
        {
            actor = Create(null, 0, path, _ => settings, settings);
            if (actor.Error is { } problem)
            {
                throw new LevelEditException("script_errors", $"{Title(actor)} cannot run: {problem.Message}", problem.Hint);
            }

            _actors.Add(actor);
        }

        actor.Simulation!.Tell(signal, _now - actor.Born);
    }

    // For the one that is touched, and for the groups that it is in.
    private void NoticeTouches()
    {
        var motion = _document.Motion;
        motion.AreTouchesWanted = _actors.Exists(actor => actor.Hears(ScriptSignal.Touched));
        foreach (var touch in motion.Touches)
        {
            Say(touch.One, touch.Other, touch);
            Say(touch.Other, touch.One, touch);
        }

        void Say(StableId to, StableId from, in Touch touch)
        {
            if (!_document.Registry.TryGetEntity(to, out var entity))
            {
                return;
            }

            var number = _stage.NumberOf(from);
            for (Entity? at = entity; at is { } one; at = _document.GroupOf(one))
            {
                if (_stage.NumberOf(_document.IdOf(one)) is var it and >= 0)
                {
                    _news.Add(new ScriptSignal(ScriptSignal.Touched)
                    {
                        To = new ScriptBlock(it), From = number < 0 ? ScriptBlock.None : new ScriptBlock(number), Place = Pose.At(touch.Place), Number = touch.Speed
                    });
                }
            }
        }
    }

    private void Deliver(long now)
    {
        if (_news.Count == 0)
        {
            return;
        }

        foreach (var signal in _news)
        {
            foreach (var actor in _actors)
            {
                if (actor.Simulation != null && (signal.To.IsNone || (actor.Who is { } who && (who.Number == signal.To.Number || who.Copies.Contains(signal.To.Number)))))
                {
                    actor.Simulation.Tell(signal with { From = SeenBy(actor, signal.From), About = SeenBy(actor, signal.About) }, now - actor.Born);
                }
            }
        }

        _news.Clear();
    }

    // Of another copy it only knows that there is one.
    private ScriptBlock SeenBy(Actor actor, ScriptBlock block)
    {
        if (block.IsNone)
        {
            return block;
        }

        foreach (var copy in _stage.CopiesAround(block.Number))
        {
            if (actor.Who?.Copies.Contains(copy) != true)
            {
                return new ScriptBlock(copy);
            }
        }

        return block;
    }

    private ScriptJoint? JointNamed(string name)
    {
        lock (_jointsGate)
        {
            if (!_joints.TryGetValue(name, out var known))
            {
                _joints.Add(name, known = IdOfJoint(name) is { } id && _machines is { } machines && machines.Read(_document, id) is var reading ? new ScriptJoint(reading.Value ?? 0, reading.Motor) : null);
            }

            return known;
        }
    }

    private StableId? IdOfJoint(string name)
    {
        foreach (var entity in _document.FindByName(name))
        {
            if (_document.Registry.Has<Joint>(entity))
            {
                return _document.IdOf(entity);
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Changes while it plays
    // ---------------------------------------------------------------------------------------------------------

    /// <returns>Why it cannot go on with the changed level, or null.</returns>
    public string? Update(long files)
    {
        if (files != _files)
        {
            _files = files;
            foreach (var path in _rules.Keys.ToList())
            {
                Use(path, Read(path), true);
            }
        }

        if (_document.ContentRevision == _revision)
        {
            return null;
        }

        _revision = _document.ContentRevision;
        if (_stage.Update() is { } reason)
        {
            return reason;
        }

        // Those whose list or settings are others than before begin anew, and the rest goes on.
        for (var i = 0; i < _actors.Count; i++)
        {
            if (_actors[i] is not { Who: { } who, Index: 0 } first || !who.Source.Registry.IsAlive(who.Entity))
            {
                continue;
            }

            who.Source.Registry.TryGet<ObjectScripts>(who.Entity, out var scripts);
            var own = _actors.FindAll(actor => actor.Who == who);
            if (scripts.Items.Length == own.Count && own.TrueForAll(actor => scripts.Items[actor.Index].Path == actor.Path
                                                                             && (RulesOf(actor.Path).Document is not { } document || GivenSettings.Of(who, scripts.Items[actor.Index], document).Equals(actor.Settings))))
            {
                continue;
            }

            _actors.RemoveRange(i, own.Count);
            var others = _actors[i..];
            _actors.RemoveRange(i, others.Count);
            Add(who);
            _actors.AddRange(others);
        }

        AddNew();
        return null;
    }

    /// <summary>Lets go of everything that comes from modules.</summary>
    public void LetGo()
    {
        foreach (var actor in _actors)
        {
            actor.Simulation?.Use(null);
        }

        foreach (var (path, rules) in _rules.ToList())
        {
            _rules[path] = rules with { Program = null };
        }
    }

    /// <summary>Goes on after a swap, with the scripts as they were read before.</summary>
    public void GoOn()
    {
        foreach (var (path, rules) in _rules.ToList())
        {
            Use(path, rules.Document is { } document ? Compile(path, document) : rules, false);
        }
    }

    private void Use(string path, Rules rules, bool keepsOld)
    {
        var old = _rules[path];
        if (keepsOld && rules.Program == null && old.Program != null)
        {
            _rules[path] = old with { Problems = rules.Problems }; // The last one that could run goes on.
            return;
        }

        if (keepsOld && old.Document is { } before && rules.Document is { } now && before.Grid != now.Grid)
        {
            _rules[path] = old with { Problems = [new FlowProblem("", "The grid cannot change while the level plays.", "Stop the level and play it again.")] };
            return;
        }

        _rules[path] = rules;
        foreach (var prefab in rules.Prefabs)
        {
            _stage.Know(prefab);
        }

        foreach (var actor in _actors.Where(actor => actor.Path == path))
        {
            actor.Fault = null;
            actor.Simulation?.Use(rules.Program);
        }
    }

    public void Dispose()
    {
        _cancel.Dispose();
    }

    private static string Title(Actor actor)
    {
        return actor.Who is { } who ? $"{actor.Path} on {who.Name}" : actor.Path;
    }

    private static string Say(Actor actor, FlowProblem problem)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Title(actor)}{(problem.Box.Length > 0 ? $", box \"{problem.Box}\"" : "")}: {problem.Message}{(problem.Hint == null ? "" : $" {problem.Hint}")}");
    }

    /// <summary>A script as it was read, and the code of it. There is none when it has errors, and while modules are replaced.</summary>
    private sealed record Rules(ScriptDocument? Document, ScriptProgram? Program, IReadOnlyList<string> Prefabs, IReadOnlyList<FlowProblem> Problems);

    /// <summary>One script on one object. The one that is held as a brush is on none.</summary>
    private sealed class Actor(ActorRun run, StageActor? who, int index, string path) : IScriptHome
    {
        public StageActor? Who => who;

        /// <summary>Its place in the list of the object.</summary>
        public int Index => index;

        public string Path => path;

        public PropertyMap Settings
        {
            get;
            set;
        } = PropertyMap.Empty;

        /// <summary>When it began, in microseconds. Its own time is counted from there.</summary>
        public long Born
        {
            get;
            init;
        }

        public ScriptSimulation? Simulation
        {
            get;
            set;
        }

        /// <summary>What went wrong with this one alone, or null.</summary>
        public FlowProblem? Fault
        {
            get;
            set;
        }

        public IReadOnlyList<FlowProblem> Problems => Fault != null ? [Fault, .. run.RulesOf(path).Problems] : run.RulesOf(path).Problems;

        /// <summary>Why it cannot run, or null.</summary>
        public FlowProblem? Error => Fault ?? (run.RulesOf(path) is { Program: null } rules ? rules.Problems.FirstOrDefault(problem => problem.IsError) ?? new FlowProblem("", "It cannot run.", null) : null);

        public bool Hears(string signal)
        {
            return run.RulesOf(path).Program?.Events.Any(one => one.Event.On == signal) == true;
        }

        public long? Next => Simulation?.Next + Born;

        public bool IsGone => who != null && Simulation?.World.Find(who.Number) == null;

        public ScriptBlock Self => who == null ? ScriptBlock.None : new ScriptBlock(who.Number);

        public ScriptJoint? Joint(string name)
        {
            return run.JointNamed(name);
        }

        public void SetSpeed(string joint, double speed)
        {
            if (run.IdOfJoint(joint) is { } id && run._machines is { } machines)
            {
                machines.SetSpeed(run._document, id, speed);
            }
        }

        public void Tell(ScriptSignal signal)
        {
            run._news.Add(signal);
        }

        /// <summary>Does something, and notes what goes wrong.</summary>
        public bool Try(Action<ScriptSimulation> action)
        {
            try
            {
                action(Simulation!);
                return true;
            }
            catch (OperationCanceledException)
            {
                Fault = new FlowProblem(Simulation!.Running ?? "", string.Create(CultureInfo.InvariantCulture, $"One step took longer than {run._limits.SecondsPerTick} seconds."), "The limit is in the settings of flows.");
            }
            catch (FlowException exception)
            {
                Fault = new FlowProblem(exception.Box, exception.Message, exception.Hint);
            }

            return false;
        }
    }
}
