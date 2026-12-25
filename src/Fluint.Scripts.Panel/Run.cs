//
// Run.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>Runs the script that is open on the level that is open, or grows it there.</summary>
/// <remarks>A script that is on objects has no run of its own: it plays with the level, and the buttons are those of the level. Many can run on a level. Everything here is about the one run that <see cref="Find" /> gives.</remarks>
internal sealed class Run(Board board, IScriptRunner runner, IFlowPlayer player, IScriptGrowth? growth, ILevelEditor? levels, ILevelScripts? objects, ILevelRunner? clock, ILocalizationManager? texts)
{
    // More often nobody can read a number.
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(100);

    private const string Kind = "script";

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private (string Path, long Version)? _grownOf;
    private bool _grows;
    private TimeSpan? _looked;
    private object? _lookedAt;
    private IReadOnlyList<FlowStatus> _all = [];
    private double _speed = 1;

    /// <summary>Which script runs: the one that was opened, also when one looks at a function of another one that it calls.</summary>
    public string? Path => board.View.Trail.FirstOrDefault()?.Path;

    /// <summary>The run of the script on the level, also one that has ended, or null.</summary>
    public FlowStatus? Status
    {
        get;
        private set;
    }

    private LevelDocument? Level => board.Workspace.Current;

    /// <summary>Whether it is on objects of the level that is open, and so plays with the level.</summary>
    public bool IsOnObjects
    {
        get;
        private set;
    }

    /// <summary>What it does on an object while the level plays, or null when it is not on objects or the level is stopped.</summary>
    public ScriptTrace? WatchObject(StableId on, ScriptWatch watch)
    {
        return IsOnObjects && Level is { } level && Path is { } path ? objects!.Watch(level, path, on, watch) : null;
    }

    /// <summary>The run as others know it, or null when it was not started.</summary>
    public FlowTarget? Target => Level is { } level && Status is { } status ? new FlowTarget(level, status.Name, Kind) : (FlowTarget?)null;

    private bool IsRunning => Status is { HasEnded: false };

    /// <summary>Whether it grows living things, instead of running on the level.</summary>
    public bool Grows
    {
        get
        {
            if (Path is not { } path || board.Drawing is not { } drawing || growth == null)
            {
                return false;
            }

            if (_grownOf != (path, drawing.Version))
            {
                _grownOf = (path, drawing.Version);
                try
                {
                    _grows = growth.TakesOf(path).Length > 0;
                }
                catch (LevelEditException)
                {
                    // With mistakes in it nobody can say it, so it stays what it was.
                }
            }

            return _grows;
        }
    }

    /// <summary>Whether it says what something looks like. Such a script is a material: nothing starts it, and the views show it as soon as it is written.</summary>
    private bool IsSurface => Path is { } path && board.Drawing is { } drawing && ScriptSurfaces.IsSurface(drawing.Path == path ? drawing.Script : board.Editor.Look(path).Script);

    public void Update()
    {
        var at = (Level, Path);
        if (!Board.IsForAgent && _looked is { } last && _clock.Elapsed - last < LookEvery && at.Equals(_lookedAt))
        {
            return;
        }

        (_looked, _lookedAt) = (_clock.Elapsed, at);
        var before = Status;
        Status = Find();
        IsOnObjects = !IsRunning && clock != null && Level is { } level && Path is { } path && objects?.IsOn(level, path) == true;
        if (Status is { } status && before?.StartedBy != status.StartedBy)
        {
            _speed = status.Speed; // Also when somebody else has started it.
        }
    }

    /// <summary>The run of this script that one steers: the one that was chosen, or else the last that goes on.</summary>
    private FlowStatus? Find()
    {
        _all = Level is not { } level ? [] : [.. player.GetAll(new FlowTarget(level, Kind: Kind)).Where(status => string.Equals(status.Flow, Path, StringComparison.OrdinalIgnoreCase))];
        return _all.FirstOrDefault(status => status.Name == board.View.Run) ?? _all.LastOrDefault(status => !status.HasEnded) ?? _all.LastOrDefault();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The buttons
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Shows the buttons, in a line that has been begun.</summary>
    public void Draw(IPanelUi ui)
    {
        if (IsSurface)
        {
            ui.Text(texts.Text("surface", "Material"), ThemeColor.Muted);
            return;
        }

        if (Level is not { } level)
        {
            return;
        }

        if (Grows)
        {
            using (ui.Disabled(levels == null))
            {
                if (ui.Button("run.grow", texts.Text("grow", "Grow one"), hint: texts.Text("grow.hint", "Puts one of it into the level. Those that are there grow again with every change.")))
                {
                    Grow(level);
                }
            }

            return;
        }

        if (IsOnObjects)
        {
            DrawClock(ui, level);
            return;
        }

        var isPlaying = Status?.State == FlowState.Playing;
        using (ui.Disabled(Status?.State == FlowState.Ending))
        {
            if (ui.Button("run.play", isPlaying ? texts.Text("pause", "Pause") : texts.Text("play", "Play"), icon: isPlaying ? Icons.Pause : Icons.Play))
            {
                Do(() => _ = isPlaying ? player.Pause(Target!.Value) : IsRunning ? player.Play(Target!.Value, _speed) : Start(level, null));
            }

            if (ui.Button("run.step", texts.Text("step", "One moment further, and then a pause"), icon: Icons.Step))
            {
                Do(() => _ = IsRunning ? player.Step(Target!.Value, 1) : Start(level, 1));
            }
        }

        using (ui.Disabled(!IsRunning))
        {
            if (ui.Button("run.stop", texts.Text("stop", "Stop. What it did stays in the level as one step, which undo takes back"), icon: Icons.Stop))
            {
                Do(() => _ = player.Stop(Target!.Value));
            }
        }

        using (ui.Disabled(Status == null))
        {
            if (ui.Button("run.restart", texts.Text("restart", "From the beginning, with the level as it was before"), icon: Icons.Restart))
            {
                Do(() => _ = player.Restart(Target!.Value));
            }
        }

        var choice = NameOf(_speed);
        if (ui.Choice("run.speed", ref choice, ["1/4 ×", "1/2 ×", "1 ×", "2 ×", "4 ×", "16 ×", Fastest], "", hint: texts.Text("speed.hint", "How fast it runs. 1 is the speed of the clock.")))
        {
            _speed = SpeedOf(choice);
            if (isPlaying)
            {
                Do(() => _ = player.Play(Target!.Value, _speed));
            }
        }

        if (_all.Count > 1 && Status is { } shown)
        {
            var name = shown.Name;
            if (ui.Choice("run.which", ref name, [.. _all.Select(one => one.Name)], "", hint: texts.Text("which.hint", "This script runs several times here. The buttons and what is shown are for this one.")))
            {
                board.View.Run = name;
                _looked = null;
                Update();
            }
        }

        if (TextOf() is { } text)
        {
            ui.Text(text, ThemeColor.Muted);
        }
    }

    // The one Play of the level: machines, loose things and all other scripts go along.
    private void DrawClock(IPanelUi ui, LevelDocument level)
    {
        var motion = level.Motion;
        var isPlaying = motion.State == MotionState.Playing;
        if (ui.Button("run.play", isPlaying ? texts.Text("pause", "Pause") : texts.Text("play", "Play"), hint: texts.Text("level.play", "The whole level plays, because this script is on objects in it."), icon: isPlaying ? Icons.Pause : Icons.Play))
        {
            Do(() =>
            {
                if (isPlaying)
                {
                    clock!.Pause(level);
                }
                else
                {
                    clock!.Play(level);
                }
            });
        }

        if (ui.Button("run.step", texts.Text("level.step", "One beat further, and then a pause"), icon: Icons.Step))
        {
            Do(() => clock!.RunTo(level, motion.Time + Math.Max(board.Drawing!.Script.Beat, LevelMotion.TimeStep)));
        }

        using (ui.Disabled(motion.State == MotionState.Stopped))
        {
            if (ui.Button("run.stop", texts.Text("level.stop", "Stop. Everything goes back to where it is in the level"), icon: Icons.Stop))
            {
                Do(() => clock!.Stop(level));
            }

            if (ui.Button("run.restart", texts.Text("level.restart", "The whole level from the beginning"), icon: Icons.Restart))
            {
                Do(() =>
                {
                    clock!.Stop(level);
                    clock.Play(level);
                });
            }
        }

        ui.Text(motion.State == MotionState.Stopped ? texts.Text("level.on", "On objects") : texts.Text("state.at", "{0} s", motion.Time.ToString("0.0", CultureInfo.InvariantCulture)), ThemeColor.Muted);
    }

    /// <summary>What went wrong, below the bar.</summary>
    public void DrawProblems(IPanelUi ui)
    {
        if (IsOnObjects)
        {
            if (Level?.Motion.Message is { } message)
            {
                ui.Text(message, ThemeColor.Problem);
            }

            return;
        }

        if (Grows || Status is not { } status)
        {
            return;
        }

        if (status.Problem is { } problem)
        {
            ui.Text($"{(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message} {problem.Hint}".TrimEnd(), ThemeColor.Problem);
        }
        else if (status is { Rejected.Count: > 0, HasEnded: false })
        {
            ui.Text(texts.Text("rejected", "It goes on with the script from before, because this one has mistakes."), ThemeColor.Warning);
        }

        foreach (var note in status.Notes)
        {
            ui.Text(note, ThemeColor.Muted);
        }
    }

    private void Do(Action action)
    {
        board.Try(action);
        _looked = null;
        Update();
    }

    private FlowStatus Start(LevelDocument level, int? ticks)
    {
        return runner.Start(SessionIn(level), new FlowStart { Path = Path!, Speed = _speed, Ticks = ticks });
    }

    private void Grow(LevelDocument level)
    {
        var result = levels!.ExecuteJson(SessionIn(level), $"{{\"op\":\"grow\",\"script\":{JsonSerializer.Serialize(Path)},\"position\":[0,0,0]}}");
        if (result.Error is { } error)
        {
            board.Say($"{error.Message} {error.Hint}".TrimEnd(), true);
        }
    }

    // What it does in the level is a step of whoever has pressed the button.
    private LevelSession SessionIn(LevelDocument level)
    {
        return CommandContext.Current is { } context ? board.Workspace.SessionFor(level, context.Caller) : board.Workspace.Map.SessionIn(level);
    }

    private string Fastest => texts.Text("speed.most", "As fast as it can");

    private string NameOf(double speed)
    {
        return speed switch
        {
            0 => Fastest,
            0.25 => "1/4 ×",
            0.5 => "1/2 ×",
            _ => string.Create(CultureInfo.InvariantCulture, $"{speed:0.##} ×")
        };
    }

    private static double SpeedOf(string name)
    {
        return name switch
        {
            "1/4 ×" => 0.25,
            "1/2 ×" => 0.5,
            _ => name.EndsWith('×') && double.TryParse(name[..^1].Trim(), CultureInfo.InvariantCulture, out var speed) ? speed : 0
        };
    }

    private string? TextOf()
    {
        return Status is not { } status ? null : status.State switch
        {
            FlowState.Stopped or FlowState.Finished => texts.Text("state.ended", "Ended after {0} s", Seconds(status)),
            FlowState.Failed => texts.Text("state.failed", "Failed after {0} s", Seconds(status)),
            _ => texts.Text("state.at", "{0} s", Seconds(status))
        };
    }

    private static string Seconds(FlowStatus status)
    {
        return status.Time.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
