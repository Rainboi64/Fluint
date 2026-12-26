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
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>All scripts on the objects of one level that plays.</summary>
/// <remarks>
///     In every step all that have something to do calculate, each only from how everything was before, so they can do that on many cores. Then what they want is carried
///     out one after the other, always in the same order.
///     <para>
///         A level without a script has no stage and pays nothing in a step. The stage is made when the first script comes: with the level, by an edit while it plays, or as a
///         brush that is held.
///     </para>
/// </remarks>
internal sealed class ActorRun : IDisposable
{
    // With fewer than this it is faster to do it alone than to wake others.
    private const int Together = 16;

    // A beat that is much shorter than a step. More often in one step nobody could see it.
    private const int MostRounds = 256;

    private static readonly ScriptSignal OneStep = new(ScriptSignal.Step);

    private readonly List<Actor> _actors = [];
    private readonly Dictionary<string, CheckedScript> _checked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Rules> _rules = new(StringComparer.Ordinal);
    private readonly LevelDocument _document;
    private readonly ICellGridFactory _grids;
    private readonly Dictionary<int, JointNow?> _jointsAt = [];
    private readonly Lock _jointsGate = new();
    private readonly RunLimits _limits;
    private readonly SharedHub _shared;
    private readonly IMachines? _machines;
    private readonly List<ScriptSignal> _news = [];

    // Of touches everybody hears by themselves whom they are for, and not all in a copy.
    private readonly List<ScriptSignal> _touches = [];
    private readonly ICoreScheduler _scheduler;
    private readonly ScriptFinder _scripts;
    private readonly Func<bool> _hasScripts;
    private readonly Func<IPlayStage> _makeStage;
    private CancellationTokenSource _cancel = new();
    private long _files;
    private readonly List<(int Item, string Name, object Value)> _gives = [];
    private readonly Dictionary<(int Item, string Name), object> _settings = [];
    private HashSet<string>? _wanted;
    private IReadOnlyList<HeightField> _grounds = [];

    private long _keysVersion;
    private bool _hasNew;
    private long _now;
    private long _revision;
    private IPlayStage? _stage;

    /// <param name="document">The level.</param>
    /// <param name="makeStage">Makes what the scripts see of the level, as it is at rest.</param>
    /// <param name="hasScripts">Whether there is a script on an object of the level now, or in a copy.</param>
    /// <param name="scripts">Reads scripts.</param>
    /// <param name="scheduler">Shares the work.</param>
    /// <param name="grids">Makes the grid of a script that has one.</param>
    /// <param name="machines">Knows the joints.</param>
    /// <param name="files">The revision of the project.</param>
    public ActorRun(LevelDocument document, Func<IPlayStage> makeStage, Func<bool> hasScripts, ScriptFinder scripts, ICoreScheduler scheduler, ICellGridFactory grids, IMachines? machines, long files)
    {
        (_document, _makeStage, _hasScripts, _scripts, _scheduler, _grids, _machines, _files) = (document, makeStage, hasScripts, scripts, scheduler, grids, machines, files);
        _limits = scripts.LimitsOf(null);
        _shared = new SharedHub(document, grids, scheduler, _limits, _limits.CoresFor(null));
        _revision = document.ContentRevision;
        if (hasScripts())
        {
            AddNew();
        }
    }

    // Whoever asks for it has a script for it. What moves is where it is now as soon as the first of them calculates, see Step.
    private IPlayStage Stage => _stage ??= _makeStage();

    public IReadOnlyList<MovingPart> Begin()
    {
        return [.. _actors.Where(actor => actor.Who is { Copies.IsEmpty: true }).SelectMany(actor => Stage.Move(actor.Who!.Number))];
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
            .. _actors.Select(actor => new ActorStatus(actor.Who?.Owner is { } owner ? _document.IdOf(owner) : StableId.None, actor.Who?.Name ?? "", actor.Path, actor.Settings, Moves(actor) is { } problem ? [.. actor.Problems, problem] : actor.Problems,
                plays && actor.Simulation is { } simulation ? simulation.Variables(true) : []))
        ];
    }

    // Either a script moves something, or it is loose. What a script moves is only known when it plays, but its own object can be looked at before.
    private ScriptProblem? Moves(Actor actor)
    {
        if (actor.Who is not { } who || who.Copies.Length > 0 || _rules.GetValueOrDefault(actor.Path)?.Document is not { } script || !script.Boxes.Any(box => box.Kind == "move-block"))
        {
            return null;
        }

        var own = script.Boxes.Where(box => box.Kind == "own-block").Select(box => (box.In, box.Name)).ToHashSet();
        var move = script.Boxes.FirstOrDefault(box => box.Kind == "move-block" && (box.From.FirstOrDefault(wire => wire.Input == "block") is not { } from ? box.Set["block"] == null : own.Contains((box.In, from.Box))));
        return move != null && !script.Boxes.Any(box => ScriptKinds.PropertyOf(box.Kind) is "loose" or "loose.apart") && (new LooseMarks(who.Source).PieceOf(who.Entity) != null)
            ? new ScriptProblem(move.Name, $"It moves {who.Name}, which is loose. What is loose falls and collides, and a script cannot move it as well.", "Take the mark away, or take hold of it with \"set-property:loose\" (off) before. \"push\" pushes what is loose.")
            : null;
    }

    public IReadOnlyList<SharedGrid> Grids => _shared.Grids;

    public IReadOnlyList<StageChange> Changes => _stage?.Changes() ?? [];

    /// <summary>Every value of the level, with everybody who has to do with it.</summary>
    /// <param name="surfaces">The scripts of materials that surfaces are made of.</param>
    public IReadOnlyList<SharedValueReport> Values(IEnumerable<(string Path, CheckedScript Script, StableId Object, string Name)> surfaces)
    {
        _ = _shared.Grids; // Reads the level when no script has asked yet.
        var users = new Dictionary<string, List<SharedValueUser>>(StringComparer.Ordinal);
        foreach (var actor in _actors)
        {
            if (_checked.GetValueOrDefault(actor.Path) is { } script)
            {
                Add(script, actor.Path, actor.Who?.Owner is { } owner ? _document.IdOf(owner) : StableId.None, actor.Who?.Name ?? "");
            }
        }

        foreach (var (path, script, id, name) in surfaces)
        {
            Add(script, path, id, name);
        }

        return
        [
            .. _shared.Values.OrderBy(value => value.Name, StringComparer.Ordinal).Select(value => new SharedValueReport(value.Value, value.IsInLevel, value.Field == null ? ScriptTypes.Write(value.Now) : null,
                CountOf(value), users.GetValueOrDefault(value.Name) ?? [], [.. value.Conflicts.Values]))
        ];

        void Add(CheckedScript script, string path, StableId id, string name)
        {
            var uses = SharedUses.Of(script);
            for (var i = 0; i < uses.Length; i++)
            {
                if (!script.Variables[i].IsShared)
                {
                    continue;
                }

                if (!users.TryGetValue(script.Variables[i].Name, out var list))
                {
                    users.Add(script.Variables[i].Name, list = []);
                }

                list.Add(new SharedValueUser(path, id, name, uses[i].HasFlag(SharedUse.Reads), uses[i].HasFlag(SharedUse.Sets), uses[i].HasFlag(SharedUse.Adds)));
            }
        }

        // At rest nothing is made only to be counted.
        int CountOf(HubValue value)
        {
            return value.Field == null ? 0 : (value.Cells ?? _document.Values.AtRest(value.Name))?.Cells is { } cells ? ScriptSimulation.CountOf(cells) : 0;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Who there is
    // ---------------------------------------------------------------------------------------------------------

    private void AddNew()
    {
        foreach (var who in Stage.TakeNew())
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

        _hasNew = true;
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
                    Stage.Know(prefab);
                }
            }
            catch (LevelEditException exception)
            {
                actor.Fault = new ScriptProblem("", exception.Message, exception.Hint);
            }
        }

        if (rules.Program is not { } program || actor.Error != null)
        {
            return actor;
        }

        if (_shared.Bring(program.Script, Title(actor), out var links) is { } conflict)
        {
            actor.Fault = conflict;
            return actor;
        }

        var grid = links != null ? links.Grid : program.Script.Grid;
        actor.Simulation = new ScriptSimulation(Stage.From(who?.Copies ?? [], path), grid == null ? null : _grids.Create(grid), SeededDice.Mix(SeededDice.Mix((ulong)index, path), who?.Name ?? ""), actor.Settings, _limits,
            _scheduler, HasCells(program) ? _limits.CoresFor(null) : 1, _cancel.Token) { Home = actor, Links = links };
        actor.Simulation.Use(program);
        KnowJoints(actor.Simulation, program);
        actor.Listen(program);
        return actor;
    }

    // A joint is no thing that anybody bumps into, so it is only there for scripts that want something of it. Then its name finds it too.
    private void KnowJoints(ScriptSimulation simulation, ScriptProgram program)
    {
        if (!program.Script.Properties.Any(name => program.Script.FindProperty(name) is { Part.Length: > 0 }))
        {
            return;
        }

        foreach (var entity in _document.Objects().Where(_document.Registry.Has<Joint>).ToList())
        {
            simulation.World.Point(_document.IdOf(entity), _document.NameOf(entity));
        }
    }

    // Whether it does something for every cell, so that it is worth to share the work of it alone.
    private static bool HasCells(ScriptProgram program)
    {
        return program.Events.Any(one => one.Event.Each == ScriptEach.Cell);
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
            return new Rules(null, null, [], [new ScriptProblem("", exception.Message, exception.Hint)]);
        }
    }

    private Rules Compile(string path, ScriptDocument document)
    {
        var read = new Dictionary<string, ScriptDocument>(StringComparer.Ordinal);
        var program = _scripts.Compile(path, document, _limits, read, out var problems);
        if (program != null)
        {
            _checked[path] = program.Script;
            _wanted = null;
        }

        if (program != null && (program.Events.Count == 0 || program.Events.Any(one => one.Event.Grows.Length > 0)))
        {
            problems =
            [
                program.Events.Count == 0 ? new ScriptProblem("", "Nothing starts it.", "It needs an event, such as \"start\", \"beat\" or \"when\".")
                    : new ScriptProblem("", "It grows a living thing.", "Put one into the level with the operation grow of level-edit."),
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
        if (_actors.Count == 0)
        {
            // Nobody hears it. One that comes later begins at this time.
            _now = TimeAt(step);
            (_document.Motion.AreTouchesWanted, _document.Motion.ArePlacesWanted) = (false, false);
            _news.Clear();
            _touches.Clear();
            _stage?.Show();
            return null;
        }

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

        var before = _now;
        NoticeTouches();
        NoticeKeys(before);
        Deliver(before);
        _now = TimeAt(step);
        foreach (var actor in _actors)
        {
            if (actor.HearsSteps)
            {
                actor.Simulation!.Tell(OneStep, _now - actor.Born);
            }
        }

        if (!_actors.Exists(actor => actor.Next <= _now))
        {
            // Nobody looks at the level in this step, so nobody has to know where everything is.
            Stage.Show();
            return null;
        }

        _cancel.CancelAfter(TimeSpan.FromSeconds(_limits.SecondsPerTick));
        try
        {
            lock (_jointsGate)
            {
                _jointsAt.Clear();
            }

            Stage.Follow();
            for (var round = 0; round < MostRounds; round++)
            {
                var due = _actors.FindAll(actor => actor.Next <= _now);
                if (due.Count == 0)
                {
                    break;
                }

                do
                {
                    _grounds = _shared.Surfaces();
                    due.ForEach(actor => actor.Simulation!.Links?.Prepare());
                    LookAtSettings();
                    Calculate(due);
                    if (due.Find(actor => actor.Fault != null) is { } failed)
                    {
                        _shared.Discard(LinksOf(due));
                        return Say(failed, failed.Fault!);
                    }

                    foreach (var actor in due)
                    {
                        // One before it may have taken its object away.
                        if (!actor.Try(simulation => simulation.Finish()))
                        {
                            _shared.Discard(LinksOf(due));
                            return Say(actor, actor.Fault!);
                        }
                    }

                    _shared.Commit(LinksOf(due));
                    CarryOutGives(false);
                    due = due.FindAll(actor => actor.Simulation!.HasMore);
                } while (due.Count > 0);

                _actors.RemoveAll(actor => actor.IsGone);
                AddNew();
                CarryOutGives(true);
                if (_actors.Find(actor => actor.Error != null) is { } wrong)
                {
                    return Say(wrong, wrong.Error!);
                }
            }

            // Now and not only when somebody looks, because what is loose meets it in this step.
            Show();
            return null;
        }
        finally
        {
            _cancel.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    // Only those that some script asks for, and nothing at all when none does.
    private void LookAtSettings()
    {
        _wanted ??= [.. _checked.Values.SelectMany(script => script.Properties.Select(script.FindProperty)).Select(property => property?.Setting).OfType<string>()];
        if (_wanted.Count == 0)
        {
            return;
        }

        _settings.Clear();
        foreach (var actor in _actors)
        {
            foreach (var name in actor is { Who: not null, Simulation: not null } ? _wanted : [])
            {
                if (actor.Simulation!.SettingOf(name) is not { } value)
                {
                    continue;
                }

                // Of several with the same name, the first counts.
                _settings.TryAdd((actor.Who!.Number, name), value);
                foreach (var copy in actor.Who.Copies)
                {
                    _settings.TryAdd((copy, name), value);
                }
            }
        }
    }

    /// <summary>In the order of the scripts, so the last one counts.</summary>
    /// <param name="isLast">Whether scripts that were just made are there by now.</param>
    private void CarryOutGives(bool isLast)
    {
        _gives.RemoveAll(give =>
        {
            var isDone = false;
            foreach (var actor in _actors)
            {
                if (actor.Who is { } who && (who.Number == give.Item || who.Copies.Contains(give.Item)))
                {
                    isDone |= actor.Simulation?.Give(give.Name, give.Value) == true;
                }
            }

            return isDone || isLast;
        });
    }

    private static List<SharedLinks> LinksOf(List<Actor> actors)
    {
        return [.. actors.Select(actor => actor.Simulation!.Links).OfType<SharedLinks>()];
    }

    private static long TimeAt(long step)
    {
        return (long)Math.Round(step * LevelMotion.TimeStep * 1e6);
    }

    private void Calculate(List<Actor> due)
    {
        // One that does something for every cell shares its own work.
        var small = due.FindAll(actor => !actor.HasCells);
        var parts = (small.Count + Together - 1) / Together;
        _scheduler.Run(parts, parts < 2 ? 1 : _limits.CoresFor(null), (part, _) =>
        {
            for (var i = part * Together; i < Math.Min(small.Count, (part + 1) * Together); i++)
            {
                small[i].Try(simulation => simulation.Calculate());
            }
        });
        foreach (var actor in due.Where(actor => actor.HasCells))
        {
            actor.Try(simulation => simulation.Calculate());
        }
    }

    public void Show()
    {
        _stage?.Show();
        if (_actors.Count > 0)
        {
            _shared.Show();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What they say to each other
    // ---------------------------------------------------------------------------------------------------------

    /// <exception cref="LevelEditException">Nobody is there.</exception>
    public void Tell(ScriptSignal signal, StableId? to)
    {
        if (to is { } id)
        {
            if (_stage == null)
            {
                Update(_files); // Somebody may just have given it its first script.
            }

            if (_actors.Count == 0 && _document.Registry.TryGetEntity(id, out _))
            {
                return;
            }

            var number = Stage.NumberOf(id);
            signal = signal with { To = number >= 0 ? new ScriptBlock(number) : throw new LevelEditException("no_listener", "No script is on this object or in it.", "script-objects lists them all.") };
        }

        _news.Add(signal);
    }

    /// <summary>What one of the scripts did last. The others write nothing down.</summary>
    public ScriptTrace? Watch(string path, StableId on, ScriptWatch watch)
    {
        if (_actors.Count == 0)
        {
            return null;
        }

        var number = Stage.NumberOf(on);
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

    // For the one that is touched, for all that fall as one piece with it, and for the groups that it is in.
    private void NoticeTouches()
    {
        var motion = _document.Motion;
        motion.AreTouchesWanted = _actors.Exists(actor => actor.HearsTouches);
        motion.ArePlacesWanted = true;
        foreach (var touch in motion.Touches)
        {
            Say(touch.One, touch.Other, touch);
            Say(touch.Other, touch.One, touch);
        }

        void Say(in MotionId to, in MotionId from, in Touch touch)
        {
            var number = NumberOf(from);
            var signal = new ScriptSignal(ScriptSignal.Touched) { From = number < 0 ? ScriptBlock.None : new ScriptBlock(number), Place = Pose.At(touch.Place), Number = touch.Speed };
            if (to.Object.IsNone)
            {
                _touches.AddRange(Stage.TouchedWith(to.Thing).Select(one => signal with { To = new ScriptBlock(one) }));
                return;
            }

            for (Entity? at = _document.Registry.TryGetEntity(to.Object, out var entity) ? entity : null; at is { } one; at = _document.GroupOf(one))
            {
                if (Stage.NumberOf(_document.IdOf(one)) is var it and >= 0)
                {
                    _news.Add(signal with { To = new ScriptBlock(it) });
                }
            }
        }
    }

    /// <summary>Tells those who are on what is taken over which keys went down or up. In all steps without a change it only compares two numbers.</summary>
    private void NoticeKeys(long now)
    {
        var motion = _document.Motion;
        if (_keysVersion == motion.KeysVersion && !_hasNew)
        {
            return;
        }

        (_keysVersion, _hasNew) = (motion.KeysVersion, false);
        var isHeard = motion.TakenInStep is { } what ? HeardBy(what) : null;
        foreach (var actor in _actors)
        {
            var isTaken = actor.Who is { } who && isHeard?.Invoke(who) == true;
            if (!isTaken && !actor.IsTaken)
            {
                continue;
            }

            var held = isTaken ? motion.Keys : [];
            if (isTaken && !actor.IsTaken)
            {
                Tell(ScriptSignal.TakenOver);
            }

            foreach (var key in held.Except(actor.Keys))
            {
                Tell(ScriptSignal.Key, KeyNames.Of(key), 1);
            }

            foreach (var key in actor.Keys.Except(held))
            {
                Tell(ScriptSignal.Key, KeyNames.Of(key), 0);
            }

            if (!isTaken)
            {
                Tell(ScriptSignal.GivenBack);
            }

            (actor.IsTaken, actor.Keys) = (isTaken, held);

            void Tell(string kind, string text = "", double number = 0)
            {
                actor.Simulation?.Tell(new ScriptSignal(kind) { Text = text, Number = number }, now - actor.Born);
            }
        }
    }

    /// <summary>The scripts that hear the keys when something is taken over.</summary>
    public IEnumerable<(string Path, PropertyMap Settings)> ThatHear(MotionId what)
    {
        if (_actors.Count == 0)
        {
            return [];
        }

        var isHeard = HeardBy(what);
        return _actors.Where(actor => actor.Who is { } who && isHeard(who)).Select(actor => (actor.Path, actor.Settings));
    }

    /// <summary>Whether a script hears the keys when something is taken over: it is on that, on something of the same machine, or on a group or a copy around it.</summary>
    private Func<StageActor, bool> HeardBy(MotionId what)
    {
        var numbers = new HashSet<int>();
        var owner = _document.Registry.TryGetEntity(what.Object, out var entity) ? entity : (Entity?)null;
        if (what.Object.IsNone)
        {
            foreach (var thing in _document.Motion.Things)
            {
                if (thing.Number == what.Thing || thing.FallsWith == what.Thing)
                {
                    numbers.UnionWith(Stage.TouchedWith(thing.Number));
                    owner ??= thing.Owner;
                }
            }
        }

        var all = owner is { } known ? MachineMembers.Of(_document, known).All(_document).ToHashSet() : [];
        return who => (who.Owner is { } own && all.Contains(own)) || numbers.Contains(who.Number) || who.Copies.Any(numbers.Contains);
    }

    // Of a group that nobody knows as a whole it is the first object in it.
    private int NumberOf(in MotionId who)
    {
        if (who.Object.IsNone)
        {
            return who.Thing;
        }

        var number = Stage.NumberOf(who.Object);
        return number >= 0 || !_document.Registry.TryGetEntity(who.Object, out var entity) ? number
            : _document.AllMembersOf(entity).Select(member => Stage.NumberOf(_document.IdOf(member))).FirstOrDefault(member => member >= 0, -1);
    }

    private void Deliver(long now)
    {
        foreach (var signal in _touches)
        {
            foreach (var actor in _actors)
            {
                if (actor.Simulation != null && actor.Who?.Number == signal.To.Number)
                {
                    actor.Simulation.Tell(signal with { From = SeenBy(actor, signal.From) }, now - actor.Born);
                }
            }
        }

        _touches.Clear();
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

        foreach (var copy in Stage.CopiesAround(block.Number))
        {
            if (actor.Who?.Copies.Contains(copy) != true)
            {
                return new ScriptBlock(copy);
            }
        }

        return block;
    }

    private JointNow? JointAt(int number)
    {
        lock (_jointsGate)
        {
            if (!_jointsAt.TryGetValue(number, out var known))
            {
                var id = Stage.IdOf(number);
                _jointsAt.Add(number, known = !id.IsNone && _machines is { } machines && machines.Read(_document, id) is var reading ? new JointNow(reading.Value ?? 0, reading.Speed ?? 0, reading.MotorForce ?? 0) : null);
            }

            return known;
        }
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
        if (_stage == null)
        {
            _shared.Update(); // Somebody may have asked for the values, though nobody uses them.
            if (_hasScripts())
            {
                AddNew();
            }

            return null;
        }

        if ((_stage.Update() ?? _shared.Update()) is { } reason)
        {
            return reason;
        }

        foreach (var actor in _actors.Where(actor => actor.Fault == null))
        {
            actor.Simulation?.Point();
            if (actor.Simulation is { } simulation && RulesOf(actor.Path).Program is { } program)
            {
                KnowJoints(simulation, program);
            }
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
            actor.Simulation?.Links = null; // It knows the script.
        }

        _checked.Clear();
        _wanted = null;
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

        if (keepsOld && old.Document is { } before && rules.Document is { } now && (before.Grid, before.GridName) != (now.Grid, now.GridName))
        {
            _rules[path] = old with { Problems = [new ScriptProblem("", "The grid cannot change while the level plays.", "Stop the level and play it again.")] };
            return;
        }

        _rules[path] = rules;
        foreach (var prefab in rules.Prefabs)
        {
            Stage.Know(prefab);
        }

        foreach (var actor in _actors.Where(actor => actor.Path == path))
        {
            actor.Fault = null;
            if (actor.Simulation is not { } simulation)
            {
                continue;
            }

            if (rules.Program is { } program)
            {
                actor.Fault = _shared.Bring(program.Script, Title(actor), out var links);
                simulation.Links = links;
                Fit(simulation, links != null ? links.Grid : program.Script.Grid);
            }

            simulation.Use(actor.Fault == null ? rules.Program : null);
            actor.Listen(rules.Program);
        }
    }

    /// <summary>Gives a script that has other variables in its cells than before a grid for them. What it knew already stays.</summary>
    private void Fit(ScriptSimulation simulation, CellGridInfo? info)
    {
        if (info == null || simulation.Grid is not { } old || old.Info.Layers.SequenceEqual(info.Layers))
        {
            return;
        }

        var grid = _grids.Create(info);
        for (var i = 0; i < info.Layers.Length; i++)
        {
            if (old.Info.Layers.IndexOf(info.Layers[i]) is >= 0 and var before)
            {
                Array.Copy(old.CellsOf(before), grid.CellsOf(i), (int)info.CellCount);
            }
        }

        simulation.Grid = grid;
    }

    public void Dispose()
    {
        _cancel.Dispose();
    }

    private static string Title(Actor actor)
    {
        return actor.Who is { } who ? $"{actor.Path} on {who.Name}" : actor.Path;
    }

    private static string Say(Actor actor, ScriptProblem problem)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Title(actor)}{(problem.Box.Length > 0 ? $", box \"{problem.Box}\"" : "")}: {problem.Message}{(problem.Hint == null ? "" : $" {problem.Hint}")}");
    }

    /// <summary>A script as it was read, and the code of it. There is none when it has errors, and while modules are replaced.</summary>
    private sealed record Rules(ScriptDocument? Document, ScriptProgram? Program, IReadOnlyList<string> Prefabs, IReadOnlyList<ScriptProblem> Problems);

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
        public ScriptProblem? Fault
        {
            get;
            set;
        }

        public IReadOnlyList<ScriptProblem> Problems => [.. Fault != null ? [Fault] : Array.Empty<ScriptProblem>(), .. run.RulesOf(path).Problems, .. (Simulation?.Missing ?? []).Select(ScriptFrame.MissingItem).Select(gone => new ScriptProblem(gone.Box, gone.Message, gone.Hint, false))];

        /// <summary>Why it cannot run, or null.</summary>
        public ScriptProblem? Error => Fault ?? (run.RulesOf(path) is { Program: null } rules ? rules.Problems.FirstOrDefault(problem => problem.IsError) ?? new ScriptProblem("", "It cannot run.", null) : null);

        /// <summary>Whether it wants to know what touches it. This and the next are asked in every step, so they are found out only once.</summary>
        public bool HearsTouches
        {
            get;
            private set;
        }

        /// <summary>Whether something in it happens in every step.</summary>
        public bool HearsSteps
        {
            get;
            private set;
        }

        /// <summary>Whether what it is on is taken over.</summary>
        public bool IsTaken
        {
            get;
            set;
        }

        /// <summary>The keys that are held for it.</summary>
        public ImmutableArray<Key> Keys
        {
            get;
            set;
        } = [];

        public void Listen(ScriptProgram? program)
        {
            (HearsTouches, HearsSteps) = (Hears(ScriptSignal.Touched), Hears(ScriptSignal.Step));

            bool Hears(string signal)
            {
                return program?.Events.Any(one => one.Event.On == signal) == true;
            }
        }

        /// <summary>Whether it does something for every cell.</summary>
        public bool HasCells => run.RulesOf(path).Program is { } program && ActorRun.HasCells(program);

        public long? Next => Simulation?.Next + Born;

        public bool IsGone => who != null && Simulation?.World.Find(who.Number) == null;

        public ScriptBlock Self => who == null ? ScriptBlock.None : new ScriptBlock(who.Number);

        public JointNow? Joint(ScriptBlock joint)
        {
            return run.JointAt(joint.Number);
        }

        public object? SettingOf(ScriptBlock item, string name)
        {
            return run._settings.GetValueOrDefault((item.Number, name));
        }

        public void Give(ScriptBlock item, string name, object value)
        {
            run._gives.Add((item.Number, name, value));
        }

        public bool IsKeyHeld(Key key)
        {
            return Keys.Contains(key);
        }

        public SurfacePoint? On(Vector3 point, Vector3 along)
        {
            SurfacePoint? nearest = null;
            foreach (var ground in run._grounds)
            {
                if (ground.Find(point, along) is { } found && (nearest is not { } other || (found.Position - point).LengthSquared() < (other.Position - point).LengthSquared()))
                {
                    nearest = found;
                }
            }

            return nearest;
        }

        public void Tell(ScriptSignal signal)
        {
            run._news.Add(signal);
        }

        public void TakeOver(ScriptBlock block)
        {
            run._document.Motion.TakeOver(block.IsNone ? null : run.Stage.MotionOf(block.Number));
        }

        public void Follow(ScriptBlock block, double distance, double height, double soft)
        {
            run._document.Motion.Camera = new MotionCamera(run.Stage.MotionOf(block.Number), distance, height, soft);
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
                Fault = new ScriptProblem(Simulation!.Running ?? "", string.Create(CultureInfo.InvariantCulture, $"One step took longer than {run._limits.SecondsPerTick} seconds."), RunLimits.Hint);
            }
            catch (ScriptException exception)
            {
                Fault = new ScriptProblem(exception.Box, exception.Message, exception.Hint);
            }

            return false;
        }
    }
}
