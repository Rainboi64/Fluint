//
// Run.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>Runs the script that is open on the level that is open, or grows it there.</summary>
/// <remarks>Everything here is about the run of this script. <see cref="Find" /> is the only place that knows how to tell it from others.</remarks>
internal sealed class Run(Board board, IScriptRunner runner, IFlowPlayer player, IScriptGrowth? growth, ILevelEditor? levels, ILocalizationManager? texts)
{
    // More often nobody can read a number.
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(100);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private (string Path, long Version)? _grownOf;
    private bool _grows;
    private TimeSpan? _looked;
    private object? _lookedAt;
    private string? _other;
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
        if (Status is { } status && before?.StartedBy != status.StartedBy)
        {
            _speed = status.Speed; // Also when somebody else has started it.
        }
    }

    private FlowStatus? Find()
    {
        _other = null;
        if (Level is not { } level || player.SourceOf(level) is not { } source)
        {
            return null;
        }

        var status = player.GetStatus(level);
        if (source.Kind == "script" && string.Equals(source.Path, Path, StringComparison.OrdinalIgnoreCase))
        {
            return status;
        }

        _other = status is { HasEnded: false } ? FlowFiles.NameOf(source.Path) : null;
        return null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The buttons
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Shows the buttons, in a line that has been begun.</summary>
    public void Draw(IPanelUi ui)
    {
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

        var isPlaying = Status?.State == FlowState.Playing;
        using (ui.Disabled(_other != null || Status?.State == FlowState.Ending))
        {
            if (ui.Button("run.play", isPlaying ? texts.Text("pause", "Pause") : texts.Text("play", "Play"), icon: isPlaying ? Icons.Pause : Icons.Play))
            {
                Do(() => _ = isPlaying ? player.Pause(level) : IsRunning ? player.Play(level, _speed) : Start(level, null));
            }

            if (ui.Button("run.step", texts.Text("step", "One moment further, and then a pause"), icon: Icons.Step))
            {
                Do(() => _ = IsRunning ? player.Step(level, 1) : Start(level, 1));
            }
        }

        using (ui.Disabled(!IsRunning))
        {
            if (ui.Button("run.stop", texts.Text("stop", "Stop. What it did stays in the level as one step, which undo takes back"), icon: Icons.Stop))
            {
                Do(() => _ = player.Stop(level));
            }
        }

        using (ui.Disabled(Status == null))
        {
            if (ui.Button("run.restart", texts.Text("restart", "From the beginning, with the level as it was before"), icon: Icons.Restart))
            {
                Do(() => _ = player.Restart(level));
            }
        }

        var choice = NameOf(_speed);
        if (ui.Choice("run.speed", ref choice, ["1/4 ×", "1/2 ×", "1 ×", "2 ×", "4 ×", "16 ×", Fastest], "", hint: texts.Text("speed.hint", "How fast it runs. 1 is the speed of the clock.")))
        {
            _speed = SpeedOf(choice);
            if (isPlaying)
            {
                Do(() => _ = player.Play(level, _speed));
            }
        }

        if (TextOf() is { } text)
        {
            ui.Text(text, ThemeColor.Muted);
        }
    }

    /// <summary>What went wrong, below the bar.</summary>
    public void DrawProblems(IPanelUi ui)
    {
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
        var result = levels!.ExecuteJson(SessionIn(level), $"{{\"op\":\"grow\",\"flow\":{JsonSerializer.Serialize(Path)},\"position\":[0,0,0]}}");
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
        if (_other != null)
        {
            return texts.Text("other_runs", "{0} is running here.", _other);
        }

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
