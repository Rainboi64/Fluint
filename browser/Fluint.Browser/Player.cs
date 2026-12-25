//
// Player.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Windowing;
using Fluint.Windowing.Browser;

namespace Fluint.Browser;

/// <summary>Shows the level that is open and does what the buttons of the page say. There are no panels yet, so the buttons are those of the page.</summary>
internal sealed class Player : IPuppet
{
    private readonly ILevelDocuments _documents;
    private readonly IGraphicsFactory _factory;
    private readonly ILogger _logger;
    private readonly Projects _projects;
    private readonly ILevelRunner _runner;
    private readonly ILocalizationManager? _texts;
    private readonly ILevelVisit _visit;
    private readonly LevelWorkspace _workspace;
    private readonly string _look = Page.Option("look") is { Length: > 0 } look ? look : ViewLooks.Materials;
    private (string Text, double Age) _said = ("", 0);
    private (string State, string Time, string Walk, string Hand, string Hint) _shown;
    private PictureOnScreen? _screen;
    private IWindow? _window;

    // The camera can only fit a level into a picture that has a size, so it waits for the first one.
    private bool _isNew;
    private bool _hasPicture;

    public Player(IGraphicsFactory factory, ILevelVisit visit, ILevelRunner runner, ILevelDocuments documents, ILevelEditor editor, LevelWorkspace workspace, ILogger logger,
        ILocalizationManager? texts = null)
    {
        (_factory, _visit, _runner, _documents, _workspace, _logger, _texts) = (factory, visit, runner, documents, workspace, logger, texts);
        _projects = new Projects(workspace, documents, editor, "/projects");
    }

    public void SetPossessed(IWindow possessor)
    {
        _window = possessor;
    }

    public void OnLoad()
    {
        _workspace.Current = _documents.Create();
        _workspace.Documents.Add(_workspace.Current);
        _screen = new PictureOnScreen(_factory);
        Page.Label("play", Text("play", "Play"), Text("play.hint", "Let everything run"));
        Page.Label("pause", Text("pause", "Pause"), Text("pause.hint", "Let time stand still"));
        Page.Label("stop", Text("stop", "Stop"), Text("stop.hint", "Stop, and put everything back"));
        Page.Label("walk", Text("walk", "Walk"), Text("walk.hint", "Walk through the level on foot. Esc leaves."));
        Page.Label("fly", Text("fly", "Fly"), Text("fly.hint", "Fly through the level. Esc leaves."));
        Page.Label("leave", Text("leave", "Leave"), Text("leave.hint", "Look at the level from outside again"));
        Page.Label("all", Text("all", "Show all"), Text("all.hint", "Look at the whole level"));
        Page.Label("open", Text("open", "Open…"), Text("open.hint", "A .level file, or the folder of a project as a .zip file. It stays in this page and is sent nowhere."));
        Page.Label("drop", Text("drop", "Drop a level or a zipped project here. It stays in this page and is sent nowhere."), "");
        Page.Label("click", Text("click", "Click to look around with the mouse"), "");
    }

    public void PreRender(double delay)
    {
        foreach (var wish in Page.TakeWishes())
        {
            Do(wish.Split(':', 2));
        }

        var size = new Vector2(_window!.Size.X, _window.Size.Y);
        _screen!.Show(_visit.Draw(new VisitFrame(_window.InputManager!, _window.GestureManager.Snapshot, delay, size, _window.ScaleRate, true, _look) { IsTouch = _window.InputManager is PageInput { IsTouch: true } }), size * _window.ScaleRate);
        if (_isNew)
        {
            _isNew = false;
            _visit.ShowAll();
        }
        else if (!_hasPicture && _projects.IsOpen)
        {
            _hasPicture = true;
            Page.FirstPicture();
        }

        Tell();
    }

    private void Do(string[] wish)
    {
        var level = _workspace.Current!;
        try
        {
            switch (wish[0])
            {
                case "play":
                    _runner.Play(level);
                    break;
                case "pause":
                    _runner.Pause(level);
                    break;
                case "stop":
                    _runner.Stop(level);
                    break;
                case "walk":
                    _visit.Walk = MapWalk.OnFoot;
                    break;
                case "fly":
                    _visit.Walk = MapWalk.Flying;
                    break;
                case "leave":
                    _visit.Walk = null;
                    break;
                case "all":
                    _visit.Walk = null;
                    _visit.ShowAll();
                    break;
                case "file":
                    Opened(_projects.Open(wish[1], Page.TakeFile()));
                    break;
                case "level":
                    Opened(_projects.Open(wish[1]));
                    break;
                case "run":
                    Page.Result(Run.Measure(level, _runner, double.Parse(wish[1], CultureInfo.InvariantCulture)));
                    break;
                case "places":
                    Page.Result(Run.Places(level));
                    break;
            }
        }
        catch (LevelEditException exception)
        {
            Page.Say($"{exception.Message} {exception.Hint}".Trim(), true);
        }
        catch (Exception exception) when (wish[0] is "file" or "level")
        {
            // Anything can be in a file that somebody drops here, and the level that was there goes on.
            _logger.Error(exception, "[{0}] {1} cannot be opened", "Page", wish[1]);
            Page.Say(Text("cannot_open", "\"{0}\" cannot be opened. {1}", wish[1], exception.Message), true);
        }

        void Opened(LevelDocument opened)
        {
            _runner.Stop(level);
            _visit.Walk = null;
            _isNew = true;
            Page.Levels([.. _projects.Levels], opened.Path ?? "");
        }
    }

    // The page only hears what has changed.
    private void Tell()
    {
        var message = _visit.Message;
        if (message.Text.Length > 0 && (message.Text != _said.Text || message.Age < _said.Age))
        {
            Page.Say(message.Text, message.IsProblem);
        }

        _said = (message.Text, message.Age);
        var motion = _workspace.Current!.Motion;
        var walk = _visit.Walk;
        var now = (motion.State.ToString().ToLowerInvariant(), motion.State == MotionState.Stopped ? "" : string.Create(CultureInfo.InvariantCulture, $"{motion.Time:0.0} s"),
            walk == null ? "" : walk == MapWalk.OnFoot ? "foot" : "flying",
            motion.Hand != null ? "holds" : _visit.CanTake ? "can" : "",
            _visit.Hint ?? (motion.State == MotionState.Playing ? Text("hint.playing", "Drag something that moves, and let go to throw it. Anywhere else a drag turns the view.")
                : Text("hint", "Drag: turn the view   Scroll: closer or further   Right button: look around")));
        if (now != _shown)
        {
            _shown = now;
            Page.Show(_shown.State, _shown.Time, _shown.Walk, _shown.Hand, _shown.Hint);
        }
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the player.
        var text = _texts?.Fetch($"player.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }
}
