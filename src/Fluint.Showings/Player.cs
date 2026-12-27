//
// Player.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;
using Fluint.Layer.UI.Panels;

namespace Fluint.Showings;

/// <inheritdoc cref="IShowings" />
/// <remarks>
///     The hand is <see cref="IInputScript.Lead" />: the window cannot tell it from a mouse and a keyboard, so what is shown is what really happens. The example is
///     <see cref="MapState.Stage" />, a copy that belongs to nobody. What a step changes is written down while it plays, and in the turn of the person that tells how far they are.
/// </remarks>
public sealed partial class Player(ModulePacket packet, LevelWorkspace workspace, ILevelDocuments? documents = null, ILevelEditor? editor = null, IPanelHost? panels = null, IPanelLayout? layout = null,
    IInputScript? script = null, ILocalizationManager? texts = null, ISolidTriangulator? triangulator = null) : IShowings, IDisposable
{
    private const string Us = "Fluint";

    private readonly InstancedView<IReadOnlyList<IShowingSource>> _sources = packet.ViewInstances<IReadOnlyList<IShowingSource>>(modules => [.. modules.OfType<IShowingSource>()]);
    private Showing? _offered;
    private Run? _run;

    /// <summary>Seconds. Tests have a clock of their own.</summary>
    internal Func<double> Clock
    {
        get;
        set;
    } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <inheritdoc cref="Showings.Hand.Hurry" />
    internal double Hurry
    {
        get;
        set;
    } = 1;

    private MapState Map => workspace.Map;

    /// <summary>What went wrong last, until something else is shown.</summary>
    internal string? Problem
    {
        get;
        private set;
    }

    /// <summary>What to do next in the person's own level, after <see cref="Begin" />.</summary>
    internal string? Next
    {
        get;
        private set;
    }

    /// <summary>The hand while it plays, or null.</summary>
    internal Hand? Hand => _run is { Leading: not null } run ? run.Hand : null;

    /// <summary>The keys and what else the hand does, for the step that is shown now, and how each of them looks.</summary>
    internal IReadOnlyList<PlateKey> Keys => (_run == null || _run.Build != null) && (_run?.Build ?? Seen) is { } build && (_run != null || !build.IsDone) ? KeysOf(build) : Hand is { } hand
        ? [.. hand.Shown.Select((name, index) => new PlateKey(name, index < hand.Played - 1 || (index < hand.Played && !hand.IsKeyDown) ? KeyLook.Now : index < hand.Played ? KeyLook.Down : KeyLook.Plain))]
        : [.. TurnKeys.Select(name => new PlateKey(name, KeyLook.Now))];

    /// <summary>Whether there is a level to go back to, and not the start screen.</summary>
    internal bool HasLevel => !workspace.Start.IsOpen;

    internal string? Name => (_run?.Showing ?? _offered ?? _build?.Showing)?.By;

    /// <summary>The sentence of what the hand does now, or null when there is only that of the step.</summary>
    internal string? Says => _run?.Says;

    public IReadOnlyList<Showing> All => [.. _sources.Value.SelectMany(source => source.Showings).DistinctBy(showing => showing.Id)];

    public ShowingState? Now => _run is { Build: null } run ? new ShowingState(run.Showing, run.Phase, run.Step) : _offered is { } offered ? new ShowingState(offered, ShowingPhase.Offered, 0)
        : (_run?.Build ?? Seen) is { } build ? new ShowingState(build.Showing, _run == null && build.IsDone ? ShowingPhase.Done : ShowingPhase.Building, Math.Min(_run?.Of ?? build.At, build.Steps.Count - 1)) : null;

    public string? WhyNot()
    {
        return !Map.IsOpen || workspace.Current is not { } current || Map.Panes.Count == 0 ? texts.Text("no_view", "Open a view first.")
            : script == null || documents == null || editor == null || panels == null || layout == null ? texts.Text("cannot", "This Fluint cannot show it.")
            : _run == null && Map.SessionIn(current).History.Transaction != null ? texts.Text("busy", "Finish what you are drawing or moving first.") : null;
    }

    public void Play(Showing showing)
    {
        Check(showing);
        if (WhyNot() is { } reason)
        {
            throw new LevelEditException("not_now", reason);
        }

        EndShown();
        showing = Kept(showing);
        if (showing.IsBuild)
        {
            if (showing.Sample != null)
            {
                Wait(showing);
            }
            else
            {
                Begin(showing, workspace.Current!);
            }

            return;
        }

        var level = workspace.Current!;
        var run = new Run(showing, level, Example(showing.Stage), ViewFor(), new Dictionary<string, MapViewInfo>(Map.Views), layout!.Alone, new Hand(Clock) { Hurry = Hurry }) { SessionIn = Map.SessionIn };
        _run = run;
        Start(run);
    }

    public void Offer(Showing showing)
    {
        Check(showing);
        EndShown();
        _offered = Kept(showing);
    }

    public void End()
    {
        if ((_offered ?? _run ?? (object?)Problem ?? Next) == null)
        {
            _build = null; // What was built stays.
        }

        EndShown();
    }

    // A build goes on after something else was shown.
    private void EndShown()
    {
        (_offered, Problem, Next) = (null, null, null);
        if (_run is not { } run)
        {
            return;
        }

        _run = null;
        run.Leading?.Dispose();
        Map.LeaveStage();
        if (run.Build != null)
        {
            return; // It has left the views as they are.
        }

        Look(run.Views);
        if (layout!.Alone != run.Alone)
        {
            Try(() => layout.ShowAlone(run.Alone));
        }
    }

    public bool CanBegin(Showing showing)
    {
        ArgumentNullException.ThrowIfNull(showing);
        // Behind the start screen there is nothing of the person to begin with.
        return _run == null && !workspace.Start.IsOpen && showing.Begins is { } action && Map.IsOpen && panels != null && ActionOf(action, Map.ActiveView) is { Run: not null, Problem: null };
    }

    public void Begin(Showing showing)
    {
        ArgumentNullException.ThrowIfNull(showing);
        EndShown();
        if (!CanBegin(showing))
        {
            throw new LevelEditException("not_now", texts.Text("not_now", "Not possible now."));
        }

        ActionOf(showing.Begins!, Map.ActiveView)!.Run!();
        Next = showing.Then;
    }

    public void Dispose()
    {
        Map.IsGuided = Map.IsGuided && !_isGuided;
        EndShown();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The example
    // ---------------------------------------------------------------------------------------------------------

    private void Check(Showing showing)
    {
        ArgumentNullException.ThrowIfNull(showing);
        if (showing.Steps.Count == 0 || string.IsNullOrWhiteSpace(showing.Title) || string.IsNullOrWhiteSpace(showing.Answer))
        {
            throw new LevelEditException("empty", "A showing needs a title, an answer and at least one step.");
        }

        var hand = showing.Steps.Concat(showing.Steps.SelectMany(step => step.Parts)).ToList();
        if (hand.FirstOrDefault(step => step.Presses is { } key && !IsFixed(key)) is { } written)
        {
            throw new LevelEditException("key", $"\"{written.Presses}\" is a key that the person can change.", "Only Enter, Esc, Tab, Backspace, Space and the arrows can be written, also with Shift. For everything else say with \"does\" what it does.");
        }

        if (hand.FirstOrDefault(step => (step.Hand != ShowingHand.Points && (step.At, step.Spot) is (null, null)) || (step.Hand is ShowingHand.Drag or ShowingHand.Move && (step.To, step.ToSpot) is (null, null))) is { } where)
        {
            throw new LevelEditException("no_place", $"The step \"{where.Says}\" uses the mouse but does not say where: \"at\", and for a drag or a move \"to\" as well.");
        }

        if (showing.IsBuild)
        {
            CheckBuild(showing);
        }
        else if (documents != null && editor != null)
        {
            Example(showing.Stage);
        }
    }

    // An agent can write one, so that it is told what is wrong before anybody sees it.
    private void CheckBuild(Showing showing)
    {
        if (triangulator == null)
        {
            throw new LevelEditException("cannot", texts.Text("cannot", "This Fluint cannot show it."));
        }

        var names = new HashSet<string>();
        foreach (var step in showing.Steps)
        {
            if (step.Goal is not { } goal)
            {
                throw new LevelEditException("no_goal", $"The step \"{step.Says}\" has no \"goal\", so nobody would see that it is done.", "In a build every step needs one.");
            }

            if ((goal.Sign is ShowingSign.Opening or ShowingSign.Cover or ShowingSign.Material && goal.Of == null) || (goal.Sign == ShowingSign.Look && goal.Look == null))
            {
                throw new LevelEditException("goal", $"The goal of the step \"{step.Says}\" does not say {(goal.Sign == ShowingSign.Look ? "which \"look\"" : "what it is \"of\"")}.");
            }

            var used = step.Parts.SelectMany(part => (ShowingSpot?[])[part.Spot, part.ToSpot]).OfType<ShowingSpot>().Select(spot => spot.Of).Append(goal.Of ?? "").Where(name => name.Length > 0);
            if (used.FirstOrDefault(name => !names.Contains(name)) is { } unknown)
            {
                throw new LevelEditException("unknown", $"The step \"{step.Says}\" is about \"{unknown}\", but no step before it has a goal with that \"name\".");
            }

            if (goal.Name != null)
            {
                names.Add(goal.Name);
            }
        }
    }

    // With lists of its own: those of another module would keep it in memory after it was replaced.
    private static Showing Kept(Showing showing)
    {
        return showing with { Steps = showing.Steps.Select(step => step with { Parts = step.Parts.ToArray() }).ToArray(), Stage = showing.Stage with { Selected = showing.Stage.Selected.ToArray() } };
    }

    // Those that nobody can give another meaning, because fields and lists have them.
    private static bool IsFixed(string stroke)
    {
        try
        {
            return Hand.Read(stroke).All(key => key is Key.LeftShift or Key.Enter or Key.Escape or Key.Tab or Key.Backspace or Key.Space or Key.Up or Key.Down or Key.Left or Key.Right);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // A copy, so that nothing in it can change a file.
    private LevelDocument Example(ShowingStage stage)
    {
        var example = documents!.Create().Copy();
        var session = example.OpenSession(Us, LevelUserKind.Console);
        var result = stage.Operations.AsSpan().Trim() is "[]" or "" ? null : editor!.ExecuteJson(session, stage.Operations);
        example.CloseSession(session);
        return result is { Ok: false, Error: { } error } ? throw new LevelEditException(error.Code, $"The example cannot be made: {error.Message}", error.Hint)
            : stage.Selected.FirstOrDefault(name => example.FindByName(name).Count == 0) is { } missing ? throw new LevelEditException("not_found", $"There is no \"{missing}\" in the example to select.")
            : example;
    }

    // The 3D view that was used last, and without one the view that was used last.
    private string ViewFor()
    {
        return Map.FindView(LevelViews.NameOf(LevelView.Perspective)) ?? (Map.Panes.ContainsKey(Map.ActiveView) ? Map.ActiveView : Map.Panes.Keys.First());
    }

    private void Start(Run run)
    {
        run.Hand.Pointer = Map.Panes.TryGetValue(run.View, out var pane) ? pane.Position + pane.Size * new Vector2(0.82f, 0.78f) : default;
        run.Hand.Show([]);
        run.Facts.Clear();
        (run.Phase, run.Step, run.HasTried) = (ShowingPhase.Playing, 0, false);
        Prepare(run);
        var frames = Frames(run).GetEnumerator();
        run.Leading = script!.Lead(() => Move(run, frames, GiveTurn), End);
    }

    // As in the beginning: a new copy, seen from the same place.
    private void Prepare(Run run)
    {
        run.Document = run.Example.Copy();
        Map.Enter(run.Document);
        Map.ActiveView = run.View;
        Map.Views[run.View] = new MapViewInfo(LevelView.Perspective);
        Look(new Dictionary<string, MapViewInfo> { [run.View] = new(LevelView.Perspective) });
        Try(() => layout!.ShowAlone(MapViews.PanelOf(run.View)));
        run.IsFramed = false;
        run.Session.Selection = LevelSelection.Of(run.Showing.Stage.Selected.SelectMany(run.Document.FindByName).Select(run.Document.IdOf));
    }

    // Gives views what they had, in the layout of the person, which has it.
    private void Look(IReadOnlyDictionary<string, MapViewInfo> views)
    {
        foreach (var (id, view) in views)
        {
            var panel = MapViews.PanelOf(id);
            if (layout!.IsOpen(panel) && MapViews.From(layout.StateOf(panel)) != view)
            {
                Try(() => layout.Change(panel, MapViews.StateOf(view), Us));
            }
        }
    }

    // As soon as the view has its size.
    private void Frame(Run run)
    {
        if (run.IsFramed || !Map.Panes.TryGetValue(run.View, out var pane))
        {
            return;
        }

        var stage = run.Showing.Stage;
        var box = run.Document.Bounds() ?? new LevelBounds(new Vector3(-3, 0, -3), new Vector3(3, 2, 3));
        var room = box.Size * stage.Room;
        var middle = box.Center;
        var first = new MapView(LevelView.Perspective, new LevelCamera(middle + stage.From * 10, middle, 45), pane.Size, run.View);
        run.Session.Cameras[run.View] = Fill(first.With(first.Framing(new LevelBounds(box.Min - room, box.Max + room))), new LevelBounds(box.Min - room, box.Max + room));
        run.IsFramed = true;
    }

    // As near as it can be when the keys above it and the line below it have their place. A box around it would leave most of the view empty.
    private static LevelCamera Fill(MapView view, LevelBounds box)
    {
        const float part = 0.8f;
        for (var i = 0; i < 4; i++)
        {
            var corners = Enumerable.Range(0, 8).Select(corner => view.ToScreen(new Vector3((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z))).ToList();
            var size = corners.Aggregate(Vector2.Max) - corners.Aggregate(Vector2.Min);
            var (camera, scale) = (view.Camera, MathF.Max(size.X / view.Size.X, size.Y / view.Size.Y) / part);
            view = view.With(camera with { Position = camera.Target + (camera.Position - camera.Target) * scale });
        }

        // The sentence is below it.
        var place = view.Camera;
        var down = view.Up * (Vector3.Distance(place.Position, place.Target) * 0.05f);
        return place with { Position = place.Position - down, Target = place.Target - down };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Playing
    // ---------------------------------------------------------------------------------------------------------

    private InputScriptFrame? Move(Run run, IEnumerator<bool> frames, Action<Run> then)
    {
        if (!IsThere(run))
        {
            End();
            return null;
        }

        try
        {
            if (frames.MoveNext())
            {
                return run.Hand.Frame();
            }

            run.Leading = null;
            then(run);
        }
        catch (Exception exception)
        {
            // A showing of a module or of an agent can be about something that is not there now.
            End();
            Problem = exception is LevelEditException ? exception.Message : texts.Text("failed", "This cannot be shown now: {0}", exception.Message);
        }

        return null;
    }

    // Another level was opened meanwhile, or the editor was closed.
    private bool IsThere(Run run)
    {
        return Map.IsOpen && workspace.Current == run.Level && Map.Stage == (run.Document == run.Level ? null : run.Document);
    }

    private IEnumerable<bool> Frames(Run run)
    {
        var hand = run.Hand;
        // The view gets its size first.
        for (var i = 0; i < 4 || (!Map.Panes.ContainsKey(run.View) && i < 120); i++)
        {
            yield return true;
        }

        Frame(run);
        foreach (var frame in hand.Rest(0.6))
        {
            yield return frame;
        }

        run.Facts.Add(Facts.Of(run.Session, Map, run.View));
        for (; run.Step < run.Showing.Steps.Count; run.Step++)
        {
            var step = run.Showing.Steps[run.Step];
            var began = Clock();
            foreach (var frame in Do(run, step))
            {
                yield return frame;
            }

            var isLast = run.Step == run.Showing.Steps.Count - 1;
            foreach (var frame in hand.Rest(Math.Max(TimeToRead(step.Says) - (Clock() - began) * Hurry, isLast ? 1.4 : 0.35)))
            {
                yield return frame;
            }

            run.Facts.Add(Facts.Of(run.Session, Map, run.View));
            if (isLast)
            {
                yield break;
            }
        }
    }

    private static double TimeToRead(string text)
    {
        return Math.Clamp(0.9 + text.Length * 0.05, 1.5, 5);
    }

    private IEnumerable<bool> Do(Run run, ShowingStep step)
    {
        var hand = run.Hand;
        // Looked up now and not before: what can be done depends on the steps so far.
        var strokes = StrokesOf(run, step);
        hand.Show(ShownFor(strokes, step));
        run.KeysOf[step] = hand.Shown;
        foreach (var frame in (AtOf(run, step) is { } at ? hand.Go(() => On(run, at)) : []).Concat(hand.Rest(0.6)))
        {
            yield return frame;
        }

        foreach (var stroke in strokes)
        {
            foreach (var frame in hand.Press(stroke.Keys))
            {
                yield return frame;
            }
        }

        foreach (var frame in Then())
        {
            yield return frame;
        }

        yield break;

        IEnumerable<bool> Then()
        {
            IEnumerable<bool> all = step.Types is { } text ? hand.Type(text) : [];
            all = step.Presses is { } key ? all.Concat(hand.Press(Hand.Read(key))) : all;
            Func<Vector2> to = () => On(run, ToOf(run, step)!.Value);
            all = all.Concat(step.Hand switch
            {
                ShowingHand.Click => hand.Click(step.Adds),
                ShowingHand.DoubleClick => hand.Click(step.Adds, 2),
                ShowingHand.Drag => hand.Drag(to, step.Adds),
                ShowingHand.Move => hand.Go(to, 1.2),
                _ => []
            });
            return all.Concat(hand.Scroll(step.Scrolls));
        }
    }

    private IReadOnlyList<string> ShownFor(IReadOnlyList<KeyStroke> strokes, ShowingStep step)
    {
        // A number is keys. Words in a field can be read there.
        var typed = step.Types is { } text && !text.Any(char.IsLetter) ? new[] { text } : [];
        var pressed = step.Presses is { } key ? [key] : Array.Empty<string>();
        var hand = step.Hand switch
        {
            ShowingHand.Click => texts.Text("click", "Click"),
            ShowingHand.DoubleClick => texts.Text("double_click", "Double click"),
            ShowingHand.Drag => texts.Text("drag", "Drag"),
            ShowingHand.Move => texts.Text("move", "Move"),
            _ => null
        };
        string[] mouse = hand == null ? [] : [step.Adds ? $"Shift+{hand}" : hand];
        return [.. strokes.Select(stroke => stroke.Name), .. typed, .. pressed, .. mouse];
    }

    // The way over the wheel when there is one, because there one sees where it is. In the middle of something it is the key alone: that is how one
    // ends it. The same for somebody who has taken the key of the wheel away.
    private IReadOnlyList<KeyStroke> StrokesOf(Run run, ShowingStep step)
    {
        return step.Does is { } does ? StrokesFor(does, run.View, run.Document) : [];
    }

    private IReadOnlyList<KeyStroke> StrokesFor(string does, string view, LevelDocument level)
    {
        var action = ActionOf(does, view) ?? throw new LevelEditException("no_action", texts.Text("no_action", "There is nothing called \"{0}\" to do now.", does));
        return action.Binding?.StartsWith("map.file.", StringComparison.Ordinal) == true
            ? throw new LevelEditException("outside", texts.Text("outside", "{0} is about your files, and a showing leaves those alone.", action.Title))
            : action.Problem != null ? throw new LevelEditException("not_now", $"{action.Title}: {action.Problem}")
            : action.OnWheel.Count > 0 && panels!.WheelKeys?.WheelKey != null && (Map.SessionIn(level).History.Transaction == null || action.Keys.Count == 0) ? action.OnWheel
            : action.Keys.Count > 0 ? [action.Keys[0]]
            : throw new LevelEditException("no_keys", texts.Text("no_keys", "{0} has no key now.", action.Title));
    }

    // A slice of the wheel that does the same as a key is in the list under the name of that key.
    private PanelAction? ActionOf(string does, string view)
    {
        var panel = MapViews.PanelOf(view);
        var binding = panels!.WheelOf(panel).Ways().Select(way => way.Slice).FirstOrDefault(slice => slice.Id == does)?.Action ?? does;
        return panels.ActionsOf(panel).Where(action => action.Id == does || action.Binding == binding
                                                                         || (action.Id.StartsWith("wheel.", StringComparison.Ordinal) && action.Id.EndsWith($".{does}", StringComparison.Ordinal)))
            .OrderByDescending(action => action.OnWheel.Count > 0).ThenBy(action => action.Problem != null).FirstOrDefault();
    }

    private Vector2 On(Run run, Vector3 at)
    {
        if (!Map.Panes.TryGetValue(run.View, out var pane))
        {
            return run.Hand.Pointer;
        }

        var view = MapView.Of(run.Session, run.View, Map.DirectionOf(run.View), pane.Size, Map.Views.GetValueOrDefault(run.View)?.Section);
        return pane.Position + Vector2.Clamp(view.ToScreen(at), Vector2.Zero, pane.Size);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The person's turn
    // ---------------------------------------------------------------------------------------------------------

    private void GiveTurn(Run run)
    {
        // Nothing to notice, nothing to try: it is only over.
        var canTry = Enumerable.Range(0, run.Facts.Count - 1).Any(i => Facts.Differ(run.Facts[i], run.Facts[i + 1]));
        if (!canTry)
        {
            (run.Phase, run.Step) = (ShowingPhase.Done, run.Showing.Steps.Count - 1);
            return;
        }

        Prepare(run);
        (run.Phase, run.Step, run.Keys) = (ShowingPhase.Turn, 0, null);
    }

    /// <summary>Whether the person has done it themselves, and not only seen it.</summary>
    internal bool HasTried => _run is { Phase: ShowingPhase.Done, HasTried: true };

    /// <summary>Plays the same once more.</summary>
    internal void Again()
    {
        if (_run is { } run)
        {
            run.Leading?.Dispose();
            Start(run);
        }
    }

    /// <summary>Does what is next in the turn of the person, and then it is their turn again.</summary>
    internal void DoIt()
    {
        if (CanHelp && Seen is { } build && WhyNot() == null)
        {
            DoStep(build);
            return;
        }

        if (_run is not { Phase: ShowingPhase.Turn, Leading: null } run)
        {
            return;
        }

        var frames = Turn.SelectMany(step => Do(run, step).Concat(run.Hand.Rest(0.35))).GetEnumerator();
        run.Leading = script!.Lead(() => Move(run, frames, Done), () => run.Leading = null);
        return;

        // Nobody can notice a question that was opened and closed again.
        static void Done(Run run)
        {
            run.Hand.Show([]);
            var steps = run.Showing.Steps.Count;
            if (Enumerable.Range(run.Step, steps - run.Step).All(i => !Facts.Differ(run.Facts[i], run.Facts[i + 1])))
            {
                (run.Phase, run.Step, run.HasTried) = (ShowingPhase.Done, steps - 1, true);
            }
        }
    }

    internal void Accept()
    {
        if (_offered is { } showing)
        {
            try
            {
                Play(showing);
            }
            catch (LevelEditException exception)
            {
                End();
                Problem = exception.Message;
            }
        }
    }

    /// <summary>Once per frame: how far the person is.</summary>
    internal void Follow()
    {
        if (Seen is { } build)
        {
            Follow(build);
        }

        if (_run is not { } run)
        {
            return;
        }

        if (!IsThere(run))
        {
            End();
            return;
        }

        if (run.Phase != ShowingPhase.Turn)
        {
            return;
        }

        Frame(run);
        var (now, steps) = (Facts.Of(run.Session, Map, run.View), run.Showing.Steps.Count);
        // Also when a later one is done: then somebody knew another way. But not when it only leads back to how everything is already.
        for (var i = steps - 1; i >= run.Step; i--)
        {
            if (Facts.Differ(run.Facts[i], run.Facts[i + 1]) && now.Has(run.Facts[i], run.Facts[i + 1]) && !run.Facts[run.Step].Has(run.Facts[i], run.Facts[i + 1]))
            {
                (run.Step, run.Keys) = (i + 1, null);
                break;
            }
        }

        if (run.Step >= steps)
        {
            (run.Phase, run.Step, run.HasTried) = (ShowingPhase.Done, steps - 1, true);
        }
    }

    /// <summary>The steps that the person has to do now: up to the first one that can be noticed.</summary>
    internal IReadOnlyList<ShowingStep> Turn
    {
        get
        {
            if (_run is not { Phase: ShowingPhase.Turn } run)
            {
                return [];
            }

            var end = run.Step;
            while (end < run.Showing.Steps.Count - 1 && !Facts.Differ(run.Facts[end], run.Facts[end + 1]))
            {
                end++;
            }

            return [.. run.Showing.Steps.Skip(run.Step).Take(end - run.Step + 1)];
        }
    }

    /// <summary>The keys for that. They are the same as in the showing, because everything is as it was then.</summary>
    internal IReadOnlyList<string> TurnKeys
    {
        get
        {
            if (_run is not { Phase: ShowingPhase.Turn } run)
            {
                return [];
            }

            return run.Keys ??= [.. Turn.SelectMany(step => run.KeysOf.GetValueOrDefault(step) ?? [])];
        }
    }

    /// <summary>Where the person has to point, in the window, and where they have to drag from there. Null when there is no such place now.</summary>
    internal (Vector2 At, Vector2? To)? Place
    {
        get
        {
            if (_run is not { Phase: ShowingPhase.Turn, IsFramed: true } run)
            {
                return _run == null && Now?.Phase == ShowingPhase.Building && Seen is { } build ? PlaceIn(build) : null;
            }

            return Turn.FirstOrDefault(step => step.At != null) is { At: { } at } step ? (On(run, at), step is { Hand: ShowingHand.Drag, To: { } to } ? On(run, to) : null) : null;
        }
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (PanelException)
        {
            // The panel was closed meanwhile.
        }
    }

    private sealed class Run(Showing showing, LevelDocument level, LevelDocument example, string view, IReadOnlyDictionary<string, MapViewInfo> views, string? alone, Hand hand)
    {
        public Showing Showing => showing;

        /// <summary>That of the person.</summary>
        public LevelDocument Level => level;

        /// <summary>As it is in the beginning. Nobody changes it.</summary>
        public LevelDocument Example => example;

        public string View => view;

        public IReadOnlyDictionary<string, MapViewInfo> Views => views;

        public string? Alone => alone;

        public Hand Hand => hand;

        /// <summary>Before the first step, and after each.</summary>
        public List<Facts> Facts
        {
            get;
        } = [];

        public Dictionary<ShowingStep, IReadOnlyList<string>> KeysOf
        {
            get;
        } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The build that a step is done for, or null.</summary>
        public Build? Build;

        /// <summary>The step of a build that the hand does. It stays on the plate until the hand is done, also when the step is done already.</summary>
        public int Of;

        /// <summary>What the hand does now in a build.</summary>
        public ShowingStep? Part;

        /// <summary>The sentence of what the hand does, when that is not the one of the step.</summary>
        public string? Says;

        public LevelDocument Document = example;
        public bool HasTried;
        public bool IsFramed;
        public IReadOnlyList<string>? Keys;
        public IDisposable? Leading;
        public ShowingPhase Phase;
        public int Step;
        public required Func<LevelDocument, LevelSession> SessionIn;

        public LevelSession Session => SessionIn(Document);
    }
}
