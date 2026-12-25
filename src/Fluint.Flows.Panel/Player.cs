//
// Player.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Flows.Panel;

/// <summary>Runs the flow on the open level, or grows it there, and has the numbers that are shown on the wires.</summary>
internal sealed class Player(LevelWorkspace workspace, Board board, IFlowRunner runner, ILevelEditor? levels, ILocalizationManager? texts)
{
    private const double MostSpeed = 1000;

    // More often nobody can read a number.
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(100);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan? _looked;
    private object? _lookedAt;
    private long _seed;
    private double _speed = 1;
    private Dictionary<(string From, string To), FlowWireStatus> _wires = [];
    private IReadOnlyList<FlowWireStatus>? _wiresOf;
    private IReadOnlyList<Growth> _things = [];

    private LevelDocument? Level => workspace.Current;

    /// <summary>The run on the level, whichever flow it is.</summary>
    private FlowStatus? Status
    {
        get;
        set;
    }

    /// <summary>The flow that runs is the one that was opened first, also when the person looks at a box inside of it.</summary>
    private string? Path => board.View.Trail.FirstOrDefault()?.Path;

    private bool IsMine => Status != null && string.Equals(Status.Flow, Path, StringComparison.OrdinalIgnoreCase);

    private bool Grows => Path != null && board.Editor.Nodes.GetValueOrDefault(Path)?.Grows == true;

    /// <summary>Whether there are numbers to show on the wires.</summary>
    public bool IsLive => _wires.Count > 0;

    public void Update()
    {
        var at = (Level, Path);
        if (!Board.IsForAgent && _looked is { } last && _clock.Elapsed - last < LookEvery && at.Equals(_lookedAt))
        {
            return;
        }

        (_looked, _lookedAt) = (_clock.Elapsed, at);
        var before = Status;
        Status = Level == null ? null : runner.GetStatus(Level);
        _things = Level is { } level && Grows ? ThingsIn(level) : [];
        var wires = Grows ? _things.FirstOrDefault(thing => thing.Wires.Count > 0)?.Wires ?? [] : IsMine ? Status!.Wires : [];
        if (!ReferenceEquals(wires, _wiresOf))
        {
            _wiresOf = wires;
            _wires = wires.GroupBy(wire => (wire.From, wire.To)).ToDictionary(same => same.Key, same => same.First());
        }

        if (IsMine && (before == null || before.StartedBy != Status!.StartedBy || before.Seed != Status.Seed))
        {
            // Also when somebody else has started it.
            (_seed, _speed) = (Status!.Seed, Status.Speed);
        }
    }

    /// <summary>The living things of this flow, the selected ones first.</summary>
    private List<Growth> ThingsIn(LevelDocument level)
    {
        var selected = workspace.Map.SessionIn(level).Selection.Objects;
        var found = new List<(bool IsSelected, Growth Growth)>();
        foreach (var row in level.Registry.View<Grown>())
        {
            if (string.Equals(row.Item1.Flow, Path, StringComparison.OrdinalIgnoreCase))
            {
                var id = level.IdOf(row.Entity);
                found.Add((selected.Contains(id), level.Growths.Of(id)));
            }
        }

        return [.. found.OrderByDescending(thing => thing.IsSelected).Select(thing => thing.Growth)];
    }

    public FlowWireStatus? StatusOf(Strand strand)
    {
        // A run knows only boxes with C#. A wire to a box of boxes ends at the box inside that has the name of the port.
        return _wires.GetValueOrDefault((End(strand.FromBox, strand.Ends.From, "out"), End(strand.ToBox, strand.Ends.To, "in")));

        string End(string box, string end, string port)
        {
            return board.Prefix + (board.Drawing!.Flow.Find(box) is { IsFlow: true } ? $"{box}/{end[(box.Length + 1)..]}.{port}" : end);
        }
    }

    /// <summary>Another object when anything has gone through the wires since.</summary>
    public object? Seen => _wiresOf;

    /// <summary>Some of what a box has sent, or of what arrived when it sends nothing on, such as one that makes pieces.</summary>
    public IReadOnlyList<SpaceForm> SpacesOf(string box)
    {
        var sent = Forms(board.Strands.Where(strand => strand.FromBox == box).DistinctBy(strand => strand.Ends.From));
        return sent.Count > 0 ? sent : Forms(board.Strands.Where(strand => strand.ToBox == box));

        List<SpaceForm> Forms(IEnumerable<Strand> strands)
        {
            return [.. strands.SelectMany(strand => StatusOf(strand)?.Forms ?? [])];
        }
    }

    public FlowPicture? PictureOf(string layer, int most)
    {
        return Level is { } level && IsMine && !Grows ? runner.Look(level, layer, most) : null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The buttons
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IPanelUi ui)
    {
        if (Level is not { } level)
        {
            ui.Text(texts.Text("no_level", "Open a level to try this flow in it."), ThemeColor.Muted);
            return;
        }

        if (Grows)
        {
            DrawGrowing(ui, level);
            return;
        }

        var running = Status is { HasEnded: false };
        var isOther = running && !IsMine;
        var isPlaying = IsMine && Status!.State == FlowState.Playing;
        var isOpen = IsMine && running;
        using (ui.Line())
        {
            using (ui.Disabled(isOther || Status?.State == FlowState.Ending))
            {
                if (ui.Button("run.play", isPlaying ? texts.Text("pause", "Pause") : texts.Text("play", "Play"), !isPlaying))
                {
                    board.Try(() => _ = isPlaying ? runner.Pause(level) : isOpen ? runner.Play(level, _speed) : Start(level, null));
                    _looked = null;
                }

                if (ui.Button("run.step", texts.Text("step", "Step"), hint: texts.Text("step.hint", "One moment in which something happens, and then a pause.")))
                {
                    board.Try(() => _ = isOpen ? runner.Step(level, 1) : Start(level, 1));
                    _looked = null;
                }
            }

            using (ui.Disabled(!IsMine))
            {
                if (ui.Button("run.restart", texts.Text("restart", "Restart"), hint: texts.Text("restart.hint", "Puts the level back to how it was before, and starts from the beginning.")))
                {
                    board.Try(() => _ = runner.Restart(level, _seed));
                    _looked = null;
                }
            }

            using (ui.Disabled(!running))
            {
                if (ui.Button("run.stop", texts.Text("stop", "Stop"), hint: texts.Text("stop.hint", "Ends it. What it did stays in the level as one step, which undo in the level takes back.")))
                {
                    board.Try(() => _ = runner.Stop(level));
                    _looked = null;
                }
            }
        }

        using (ui.Columns(3, 3, 6))
        {
            if (ui.Number("run.speed", ref _speed, 0, MostSpeed, texts.Text("speed", "Speed"), texts.Text("speed.hint", "1 is the speed of the clock, 2 twice that, and 0 is as fast as possible."), 0.05) && isPlaying)
            {
                board.Try(() => _ = runner.Play(level, _speed));
            }

            ui.Number("run.seed", ref _seed, 0, int.MaxValue, texts.Text("seed", "Seed"), texts.Text("seed.hint", "Decides everything that is left to chance. It counts from the next start."), 1);
            ui.Text(isOther ? texts.Text("other_runs", "{0} is running on this level. Stop it first.", FlowFiles.NameOf(Status!.Flow)) : IsMine ? TextOf(Status!) : texts.Text("not_started", "Not started."), ThemeColor.Muted);
        }

        if (!IsMine)
        {
            return;
        }

        if (Status!.Problem is { } problem)
        {
            ui.Text($"{(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message} {problem.Hint}".TrimEnd(), ThemeColor.Problem);
        }
        else if (Status.Rejected.Count > 0 && running)
        {
            var rejected = Status.Rejected[0];
            ui.Text(texts.Text("rejected", "It goes on with the rules from before, because these cannot run. {0}", $"{(rejected.Box.Length > 0 ? $"{rejected.Box}: " : "")}{rejected.Message} {rejected.Hint}".TrimEnd()), ThemeColor.Warning);
        }

        foreach (var note in Status.Notes)
        {
            ui.Text(note, ThemeColor.Muted);
        }
    }

    private void DrawGrowing(IPanelUi ui, LevelDocument level)
    {
        using (ui.Line())
        {
            using (ui.Disabled(levels == null))
            {
                if (ui.Button("run.grow", texts.Text("grow", "Grow one in the level"), _things.Count == 0))
                {
                    Grow(level);
                    _looked = null;
                }
            }

            ui.Text(_things.Count == 0 ? texts.Text("grows.none", "This flow grows living things, and the level has none of them yet.")
                : _things.Count == 1 ? texts.Text("grows.one", "One in this level grows again with every change.")
                : texts.Text("grows.many", "{0} in this level grow again with every change.", _things.Count), ThemeColor.Muted);
        }

        if (_things.FirstOrDefault(thing => thing.Problem != null)?.Problem is { } problem)
        {
            ui.Text(problem, ThemeColor.Problem);
        }
    }

    private FlowStatus Start(LevelDocument level, int? ticks)
    {
        return runner.Start(SessionIn(level), new FlowStart { Path = Path!, Seed = _seed, Speed = _speed, Ticks = ticks });
    }

    private void Grow(LevelDocument level)
    {
        // Beside those that are there already.
        var east = (_things.Count * 6).ToString(CultureInfo.InvariantCulture);
        var result = levels!.ExecuteJson(SessionIn(level), $"{{\"op\":\"grow\",\"flow\":{System.Text.Json.JsonSerializer.Serialize(Path)},\"position\":[{east},0,0]}}");
        if (result.Error is { } error)
        {
            board.Say($"{error.Message} {error.Hint}".TrimEnd(), true);
        }
    }

    // What it does in the level is a step of whoever has pressed the button.
    private LevelSession SessionIn(LevelDocument level)
    {
        return CommandContext.Current is { } context
            ? workspace.SessionFor(level, context.Caller)
            : workspace.Map.SessionIn(level);
    }

    private string TextOf(FlowStatus status)
    {
        var state = status.State switch
        {
            FlowState.Playing => texts.Text("state.playing", "Plays"),
            FlowState.Paused => texts.Text("state.paused", "Paused"),
            FlowState.Ending => texts.Text("state.ending", "Ends"),
            FlowState.Finished => texts.Text("state.finished", "Has finished"),
            FlowState.Stopped => texts.Text("state.stopped", "Stopped"),
            _ => texts.Text("state.failed", "Has failed")
        };
        return texts.Text("state", "{0} at {1} s, tick {2}, {3} ms each", state, status.Time.ToString("0.##", CultureInfo.InvariantCulture), status.Ticks, status.LastTick.ToString("0.#", CultureInfo.InvariantCulture));
    }
}
