//
// Player.Builds.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;
using Fluint.Layer.UI.Panels;

namespace Fluint.Showings;

// A showing that the person builds in a level of their own. Nothing is played before they ask for it, and what tells that a step is done is the level and not what a hand did.
public sealed partial class Player
{
    /// <summary>One key on the plate.</summary>
    /// <param name="Name">What is on it.</param>
    /// <param name="Look">How it stands out.</param>
    /// <param name="Begins">Whether something new begins with it, so that it stands apart from the one before.</param>
    internal sealed record PlateKey(string Name, KeyLook Look, bool Begins = false);

    // The hand gives up when the same thing over and over leads nowhere.
    private const int MostTimes = 8;

    /// <summary>The tool that somebody has who has none.</summary>
    private const string Usual = "select";

    private Build? _build;
    private bool _isGuided;

    // A copy of a sample is on its way, and this is what will be built in it. With the level that was open then, and what it was like.
    private (Showing Showing, LevelDocument? Before, long Revision)? _waits;

    /// <summary>The build that goes on, when its level can be seen.</summary>
    private Build? Seen => _build is { } build && workspace.Current == build.Level && !workspace.Start.IsOpen && Map.IsOpen && Map.Stage == null ? build : null;

    /// <summary>Whether the hand could do the step now, or show it.</summary>
    internal bool CanHelp => Hand == null && Seen is { IsDone: false } build && build.Next.Parts.Count > 0;

    private void Begin(Showing showing, LevelDocument level)
    {
        var view = ViewFor();
        _build = new Build(showing, level, view, [.. level.Everything().Select(level.IdOf)]);
        // There is one thing to look at now. Four views show it four times, and small.
        Try(() => layout!.ShowAlone(MapViews.PanelOf(view)));
    }

    private void Wait(Showing showing)
    {
        _build = null;
        _waits = (showing, workspace.Current, workspace.Current?.Revision ?? 0);
        workspace.Start.Wanted = $"sample.{showing.Sample}";
    }

    /// <summary>Ends the build. What was built stays.</summary>
    internal void Leave()
    {
        EndShown();
        _build = null;
    }

    /// <summary>Whether the hand has done the step that comes next, and it did not help.</summary>
    internal bool HasFailed => Seen is { Tried: true };

    /// <summary>The build is over, and the person looks for something else. What they have built stays open behind the screen.</summary>
    internal void SeeSamples()
    {
        Leave();
        workspace.Start.Show(workspace.Current);
    }

    /// <summary>Once per frame: whether the level is there that a build waits for.</summary>
    internal void Await()
    {
        var isGuided = _build != null && (_run?.Build ?? Seen) != null;
        if (isGuided != _isGuided)
        {
            Map.IsGuided = _isGuided = isGuided;
        }

        if (workspace.Start.Wanted is { } wanted)
        {
            BeginWanted(wanted); // In a method of its own, because this one may cost nothing.
        }

        if (_waits is not { } waits || workspace.Start.Wanted != null || workspace.Current is not { } level || !Map.IsOpen || Map.Panes.Count == 0)
        {
            return;
        }

        if (System.IO.Path.GetFileNameWithoutExtension(level.Path) == waits.Showing.Sample)
        {
            if (!workspace.Start.IsOpen) // The screen goes a moment later.
            {
                _waits = null;
                Begin(waits.Showing, level);
            }
        }
        else if (level != waits.Before || level.Revision != waits.Revision)
        {
            _waits = null; // The person has gone on with something else.
        }
    }

    private void BeginWanted(string wanted)
    {
        if (All.FirstOrDefault(showing => showing.IsBuild && showing.Id == wanted) is { } chosen)
        {
            workspace.Start.Wanted = null;
            _offered = chosen;
            Accept(); // Says what is wrong when it cannot begin.
        }
    }

    /// <summary>How far the person is. The level is only looked at when it has changed and nobody is in the middle of something.</summary>
    private void Follow(Build build)
    {
        var level = build.Level;
        if (Map.SessionIn(level).History.Transaction != null || triangulator == null)
        {
            return;
        }

        if (build.Revision != level.Revision)
        {
            var undone = level.Sessions.Sum(session => session.History.Undo.Count);
            build.Signs = new Signs(triangulator, level, build.Before);
            Look(build, build.Signs, undone);
            build.Revision = level.Revision;
        }

        for (var i = 0; i < build.Steps.Count; i++)
        {
            if (build.Steps[i].Goal is { Sign: ShowingSign.Look, Look: { } look } && !build.Done.ContainsKey(i) && Map.LookOf(build.View) == look)
            {
                build.Done[i] = 0;
            }
        }

        if (build.At != build.Seen)
        {
            if (build.IsDone && _run == null)
            {
                PutAway(build.View, Map.SessionIn(level)); // One wants to see it, and not the handles of what was made last.
            }

            (build.Seen, build.Tried) = (build.At, false);
        }
    }

    private static void Look(Build build, Signs signs, int undone)
    {
        // What was found may be larger by now, or gone.
        foreach (var (name, finding) in build.Findings.ToList())
        {
            if (signs.Now(finding) is { } now)
            {
                build.Findings[name] = now;
            }
            else
            {
                build.Findings.Remove(name);
            }
        }

        for (var i = 0; i < build.Steps.Count; i++)
        {
            if (build.Steps[i].Goal is not { Sign: not ShowingSign.Look } goal)
            {
                continue;
            }

            // Doors get leaves and windows get panes, so a step that is done is not looked at again. Only after an undo, or when what it made is gone.
            var isDone = build.Done.TryGetValue(i, out var steps);
            if (isDone && undone >= steps && (goal.Name == null || build.Findings.ContainsKey(goal.Name)))
            {
                continue;
            }

            if (signs.Find(goal, build.Finding(goal.Of)) is { } found)
            {
                build.Done[i] = undone;
                if (goal.Name != null)
                {
                    build.Findings[goal.Name] = found;
                }
            }
            else
            {
                build.Done.Remove(i);
            }
        }

        (build.Missing, build.Counted) = build.IsDone || build.Next.Goal is not { } next ? (null, 0) : (signs.Missing(next, build.Finding(next.Of)), signs.Count(next, build.Finding(next.Of)));
        build.Shift = Vector3.Zero;
        build.Shift = build.IsDone ? Vector3.Zero : ShiftOf(build, signs);
    }

    // A second window does not go where the first one is, and neither where the person has put a door.
    private static Vector3 ShiftOf(Build build, Signs signs)
    {
        return build.Next.Goal is { Sign: ShowingSign.Opening, Of: { } of } && build.Finding(of) is { } walls && build.Parts.FirstOrDefault(part => part is { Spot: not null, ToSpot: not null }) is { } drawn
            ? signs.Free(walls, LevelBounds.FromCorners(PlaceOf(drawn.Spot!, build), PlaceOf(drawn.ToSpot!, build))) : Vector3.Zero;
    }

    /// <summary>Where a step is about, in what is there now.</summary>
    /// <exception cref="LevelEditException">There is nothing of that name.</exception>
    private static Vector3 PlaceOf(ShowingSpot spot, Build? build)
    {
        var box = spot.Of.Length == 0 ? build?.Missing : build?.Finding(spot.Of)?.Box;
        return box is { } at ? at.Min + at.Size * spot.Part + spot.By + build!.Shift : throw new LevelEditException("no_spot", $"Nothing is called \"{spot.Of}\" here.");
    }

    // ---------------------------------------------------------------------------------------------------------
    // The hand in a build
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Does the step that comes next, in the level of the person.</summary>
    private void DoStep(Build build)
    {
        var run = new Run(build.Showing, build.Level, build.Level, build.View, Map.Views, layout!.Alone, new Hand(Clock) { Hurry = Hurry }) { SessionIn = Map.SessionIn, Build = build, Of = build.At, IsFramed = true };
        PutAway(run.View, run.Session);
        Problem = null;
        run.Hand.Pointer = PointerIn(run.View);
        var frames = DoStep(run, build).GetEnumerator();
        _run = run;
        // Whatever it has done so far stays. It is the level of the person, and they can undo it.
        run.Leading = script!.Lead(() => Move(run, frames, _ => _run = null), () =>
        {
            _run = null;
            PutAway(run.View, run.Session); // But nothing half drawn follows the mouse of the person now.
        });
    }

    private IEnumerable<bool> DoStep(Run run, Build build)
    {
        var step = build.At;
        // The editor puts away what was in the hand first.
        foreach (var frame in run.Hand.Rest(0.1))
        {
            yield return frame;
        }

        for (var time = 0; time < (build.Next.Repeats || build.Next.Goal!.Count > 1 ? MostTimes : 1) && build.At == step && !build.IsDone; time++)
        {
            foreach (var part in build.Parts)
            {
                (run.Says, run.Part) = (part.Says, part);
                foreach (var frame in Turned(run, part).Concat(Do(run, part)).Concat(run.Hand.Rest(0.35)))
                {
                    yield return frame;
                }
            }

            Follow(build);
        }

        build.Tried = build.At == step;
    }

    /// <summary>Shows the step in a copy of the level as it is now. Then the person has their own again, where nothing has happened.</summary>
    internal void ShowStep()
    {
        if (!CanHelp || Seen is not { } build || WhyNot() != null)
        {
            return;
        }

        var (parts, mine) = (build.Parts, Map.SessionIn(build.Level));
        var copy = build.Level.Copy();
        var showing = new Showing(build.Showing.Id, build.Showing.Title, build.Showing.Answer, parts) { By = build.Showing.By };
        var run = new Run(showing, build.Level, copy, build.View, Map.Views, layout!.Alone, new Hand(Clock) { Hurry = Hurry }) { SessionIn = Map.SessionIn, Build = build, Of = build.At, IsFramed = true };
        _run = run;
        Map.Enter(copy);
        var session = Map.SessionIn(copy);
        (session.Grid, session.HasSeen, session.Look) = (mine.Grid, true, mine.Look);
        if (mine.Cameras.TryGetValue(run.View, out var camera))
        {
            session.Cameras[run.View] = camera;
        }

        run.Hand.Pointer = PointerIn(run.View);
        var frames = Shown().GetEnumerator();
        run.Leading = script!.Lead(() => Move(run, frames, _ => End()), End);
        return;

        IEnumerable<bool> Shown()
        {
            foreach (var frame in run.Hand.Rest(0.5))
            {
                yield return frame;
            }

            for (; run.Step < parts.Count; run.Step++)
            {
                var part = parts[run.Step];
                (run.Says, run.Part) = (part.Says, part);
                var began = Clock();
                foreach (var frame in Turned(run, part).Concat(Do(run, part)))
                {
                    yield return frame;
                }

                foreach (var frame in run.Hand.Rest(Math.Max(TimeToRead(part.Says) - (Clock() - began) * Hurry, 0.35)))
                {
                    yield return frame;
                }

                if (run.Step == parts.Count - 1)
                {
                    break;
                }
            }

            foreach (var frame in run.Hand.Rest(1.2))
            {
                yield return frame;
            }
        }
    }

    // Whatever is in the hand of the person or selected gives keys another meaning.
    private void PutAway(string view, LevelSession session)
    {
        Map.Tool = Usual;
        Map.Walks.Remove(view);
        session.Selection = LevelSelection.Empty;
        session.Inside = StableId.None;
        Map.ActiveView = view;
    }

    private Vector2 PointerIn(string view)
    {
        return Map.Panes.TryGetValue(view, out var pane) ? pane.Position + pane.Size * new Vector2(0.82f, 0.78f) : default;
    }

    /// <summary>Turns the view when what the step is about cannot be seen from here. When it can, the view stays where the person has it.</summary>
    private IEnumerable<bool> Turned(Run run, ShowingStep part)
    {
        if (!Map.Panes.TryGetValue(run.View, out var pane) || (part.At, part.Spot) is (null, null))
        {
            yield break;
        }

        var session = run.Session;
        var view = MapView.Of(session, run.View, Map.DirectionOf(run.View), pane.Size, Map.Views.GetValueOrDefault(run.View)?.Section);
        List<Vector3> places = [AtOf(run, part)!.Value, .. ToOf(run, part) is { } to ? (Vector3[])[to] : []];
        if (view.IsFlat || places.All(place => IsSeen(run, view, place)))
        {
            yield break;
        }

        var box = run.Build!.Findings.Values.Select(finding => (LevelBounds?)finding.Box).Aggregate(LevelBounds.Around(places), LevelBounds.Union)!.Value;
        var from = view.Camera.Position - view.Camera.Target;
        var angle = MathF.Atan2(from.X, from.Z);
        // The nearest side first: right, left, further right, further left.
        var next = Enumerable.Range(0, 12).Select(i => angle + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * MathF.PI / 6)
            .Select(turn => Fill(view.With(new LevelCamera(box.Center + new Vector3(MathF.Sin(turn), 0.6f, MathF.Cos(turn)) * 10, box.Center, view.Camera.Zoom) { View = LevelView.Perspective }), box))
            .Select(camera => (LevelCamera?)camera).FirstOrDefault(camera => places.All(place => IsSeen(run, view.With(camera!.Value), place)));
        if (next is not { } goal)
        {
            yield break; // From everywhere something is in front of it. Then the hand does what it can.
        }

        var (began, start) = (Clock(), view.Camera);
        for (var done = 0.0; done < 1;)
        {
            done = Math.Clamp((Clock() - began) * Hurry / 0.9, 0, 1);
            var smooth = (float)(done * done * (3 - 2 * done));
            session.Cameras[run.View] = goal with { Position = Vector3.Lerp(start.Position, goal.Position, smooth), Target = Vector3.Lerp(start.Target, goal.Target, smooth) };
            yield return true;
        }
    }

    private bool IsSeen(Run run, MapView view, Vector3 place)
    {
        if (!view.TryToScreen(place, out var at) || at.X < 20 || at.Y < 20 || at.X > view.Size.X - 20 || at.Y > view.Size.Y - 90)
        {
            return false;
        }

        return run.Build?.Signs?.IsBetween(view.Camera.Position, place) != true;
    }

    private static Vector3? AtOf(Run run, ShowingStep step)
    {
        return step.Spot is { } spot ? PlaceOf(spot, run.Build) : step.At;
    }

    private static Vector3? ToOf(Run run, ShowingStep step)
    {
        return step.ToSpot is { } spot ? PlaceOf(spot, run.Build) : step.To;
    }

    // ---------------------------------------------------------------------------------------------------------
    // What the plate says
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     The keys for the step that comes next, as they are for what is in the hand now, and how far one is with them. They stand in groups, one for each thing that is done, and only the group that is next
    ///     is bright. Asked in every frame, and only looked up when something is different.
    /// </summary>
    private IReadOnlyList<PlateKey> KeysOf(Build build)
    {
        var session = Map.SessionIn(build.Level);
        var isUnderWay = session.History.Transaction != null;
        var now = (build.At, Map.Tool, Map.Shape, session.Selection, build.Level.Revision, isUnderWay, Map.ActiveView, _run?.Part);
        if (build.KeysFor != now && (_run == null || _run.Of == build.At))
        {
            build.KeysFor = now;
            if (Map.Tool == Usual && session.Selection.Objects.IsEmpty && !isUnderWay)
            {
                Learn(build);
            }

            build.Keys = GroupsOf(build, _run?.Part, isUnderWay);
        }

        if (Hand is not { } hand)
        {
            return build.Keys;
        }

        // What the hand does is pressed on the plate at the same time.
        var first = build.Keys.ToList().FindIndex(key => key.Look == KeyLook.Now);
        return first < 0 ? build.Keys : [.. build.Keys.Select((key, index) => key.Look == KeyLook.Now && index - first == hand.Played - 1 && hand.IsKeyDown ? key with { Look = KeyLook.Down } : key)];
    }

    // With nothing in the hand and nothing selected, every tool can be taken. So that is when one sees how, also for the steps that come later.
    private void Learn(Build build)
    {
        foreach (var does in build.Steps.SelectMany(step => step.Parts).Select(part => part.Does).OfType<string>().Distinct().Where(does => !build.Known.ContainsKey(does)))
        {
            try
            {
                build.Known[does] = StrokesFor(does, build.View, build.Level);
            }
            catch (LevelEditException)
            {
                // It needs something selected.
            }
        }
    }

    private List<PlateKey> GroupsOf(Build build, ShowingStep? played, bool isUnderWay)
    {
        var parts = build.Parts;
        var next = parts.ToList().FindIndex(part => ReferenceEquals(part, played));
        if (next < 0)
        {
            next = 0;
            var ways = panels!.WheelOf(MapViews.PanelOf(build.View)).Ways().Select(way => way.Slice).ToList();
            if (isUnderWay)
            {
                next = 1 + parts.ToList().FindIndex(part => part.Hand is ShowingHand.Drag or ShowingHand.Move);
            }
            else if (parts is [{ Does: { } takes }, ..] && ways.Any(slice => slice.Id == takes && slice.IsSet == true))
            {
                next = 1; // The tool is in the hand.
            }
            else if (Map.Tool == Usual && parts is [{ Hand: ShowingHand.Click }, { Does: { } then }, ..] && ways.Any(slice => slice.Id == then && slice.Problem == null))
            {
                next = 1; // It is selected.
            }
        }

        var keys = new List<PlateKey>();
        var (group, bright) = (-1, -1);
        List<int> groups = [];
        for (var i = 0; i < parts.Count; i++)
        {
            // A number and the key that keeps it belong together.
            group += i > 0 && parts[i - 1].Types != null ? 0 : 1;
            groups.Add(group);
            bright = i == next ? group : bright;
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var isNew = i > 0 && groups[i] != groups[i - 1];
            foreach (var name in KeysNow(build, parts[i], i == 0, i == 0 && next == 0 && !isUnderWay && played == null))
            {
                keys.Add(new PlateKey(name, groups[i] == bright ? KeyLook.Now : KeyLook.Dim, isNew));
                isNew = false;
            }
        }

        return keys;
    }

    // The first one has to be possible now. When something is selected or another tool is in the hand, that is put away first. The others will be when it is their turn, so their keys are the last known ones.
    private IReadOnlyList<string> KeysNow(Build build, ShowingStep part, bool isBegin, bool isFirst)
    {
        const string away = "map.cancel";
        if (part.Does is not { } does)
        {
            // With a tool in the hand a click selects nothing.
            return ShownFor(isFirst && part.Hand == ShowingHand.Click && Map.Tool != Usual ? [.. panels!.WheelKeys?.KeysOf(away).Take(1) ?? []] : [], part);
        }

        // In the middle of something it is the key alone, and never the way over the wheel.
        if (!isBegin && panels!.WheelKeys?.KeysOf(does) is [var alone, ..])
        {
            return ShownFor([alone], part);
        }

        try
        {
            build.Known[does] = StrokesFor(does, build.View, build.Level);
            return ShownFor(build.Known[does], part);
        }
        catch (LevelEditException)
        {
            var known = build.Known.GetValueOrDefault(does) ?? panels!.WheelKeys?.KeysOf(does).Take(1).ToList() ?? [];
            return ShownFor([.. isFirst ? panels!.WheelKeys?.KeysOf(away).Take(1) ?? [] : [], .. known], part);
        }
    }

    /// <summary>The place of the step that comes next, and where a drag goes from there, in the window. Null while it cannot be seen, or something is under way.</summary>
    private (Vector2 At, Vector2? To)? PlaceIn(Build build)
    {
        var part = build.Parts.FirstOrDefault(part => (part.At, part.Spot) is not (null, null));
        if (part == null || triangulator == null || !Map.Panes.TryGetValue(build.View, out var pane) || Map.SessionIn(build.Level) is not { History.Transaction: null } session)
        {
            return null;
        }

        try
        {
            var view = MapView.Of(session, build.View, Map.DirectionOf(build.View), pane.Size, Map.Views.GetValueOrDefault(build.View)?.Section);
            var run = new Run(build.Showing, build.Level, build.Level, build.View, Map.Views, null, _idle) { SessionIn = Map.SessionIn, Build = build };
            var at = AtOf(run, part)!.Value;
            var key = (at, view.Camera, build.Level.Revision, pane);
            if (build.PlaceFor != key)
            {
                (build.PlaceFor, build.IsPlaceSeen) = (key, view.IsFlat || IsSeen(run, view, at));
            }

            return !build.IsPlaceSeen ? null : (pane.Position + view.ToScreen(at), part.Hand == ShowingHand.Drag && ToOf(run, part) is { } to ? pane.Position + view.ToScreen(to) : null);
        }
        catch (LevelEditException)
        {
            return null;
        }
    }

    private readonly Hand _idle = new(() => 0);

    /// <summary>What somebody builds, and how far they are.</summary>
    /// <param name="showing">What it is.</param>
    /// <param name="level">Where.</param>
    /// <param name="view">The view that it is seen in.</param>
    /// <param name="before">What was there in the beginning.</param>
    private sealed class Build(Showing showing, LevelDocument level, string view, HashSet<StableId> before)
    {
        public Showing Showing => showing;

        public LevelDocument Level => level;

        public string View => view;

        public IReadOnlySet<StableId> Before => before;

        public IReadOnlyList<ShowingStep> Steps => showing.Steps;

        /// <summary>The steps that are done, and how many undo steps there were then.</summary>
        public Dictionary<int, int> Done { get; } = [];

        /// <summary>What was found, by the names that the steps give it.</summary>
        public Dictionary<string, Finding> Findings { get; } = [];

        /// <summary>The first step that is not done. A later one can be done already.</summary>
        public int At => Enumerable.Range(0, Steps.Count).FirstOrDefault(i => !Done.ContainsKey(i), Steps.Count);

        public bool IsDone => At >= Steps.Count;

        public ShowingStep Next => Steps[Math.Min(At, Steps.Count - 1)];

        /// <summary>The keys that did something when it was possible.</summary>
        public Dictionary<string, IReadOnlyList<KeyStroke>> Known { get; } = [];

        /// <summary>Looks at the level as it was last.</summary>
        public Signs? Signs;

        /// <summary>How far the next place is moved, because there is something already.</summary>
        public Vector3 Shift;

        public LevelBounds? Missing;
        public long Revision = -1;
        public int Seen;

        /// <summary>The hand has done the step, and it is not done.</summary>
        public bool Tried;

        public (int, string, string, LevelSelection, long, bool, string, ShowingStep?)? KeysFor;
        public IReadOnlyList<PlateKey> Keys = [];

        /// <summary>How many of what the next step wants are there already.</summary>
        public int Counted;

        /// <summary>What the hand does next: all of the step, or when it is about several things, the part for the next one.</summary>
        public IReadOnlyList<ShowingStep> Parts
        {
            get
            {
                var (parts, count) = (Next.Parts, Next.Goal?.Count ?? 1);
                var size = parts.Count / count;
                return count == 1 || parts.Count % count != 0 ? parts : [.. parts.Skip(size * Math.Min(Counted, count - 1)).Take(size)];
            }
        }
        public (Vector3, LevelCamera, long, MapPane)? PlaceFor;
        public bool IsPlaceSeen;

        public Finding? Finding(string? name)
        {
            return name == null ? null : Findings.GetValueOrDefault(name);
        }
    }
}
