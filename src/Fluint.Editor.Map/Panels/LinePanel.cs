//
// LinePanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Localization;
using Fluint.Layer.Storage;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>
///     The quiet line at the bottom, which is there only while it has something to say: what happened, with an Undo when it can be taken
///     back; what can be done with the tool in use, and the size of what it changes; and for a new person how to begin.
/// </summary>
/// <remarks>A message comes before a hint, and a hint before the first words. A hint is shown once in each use of a tool, so that nobody has to read it again.</remarks>
public sealed class LinePanel(ModulePacket packet, ILocalizationManager texts, IApplicationStorage? storage = null) : MapPanel(packet, texts), IPanelOverlay
{
    private const string Scope = "editor.map", Key = "has_built";

    // What was said long enough, in this use of a tool.
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);
    private double _age;
    private bool? _hasBuilt;
    private int _number;
    private string _use = "";

    public override string Id => "map.line";

    public override string Title => Text("line.title", "Messages and hints");

    public bool IsOpen => Window is { } window && Now(window) != null;

    public OverlayPlace Place
    {
        get
        {
            var now = Window is { } window ? Now(window) : null;
            return new OverlayPlace(OverlayEdge.Bottom, 18, 0)
            {
                Fades = now?.Time is { } time ? TimeSpan.FromSeconds(time) : null, News = $"{_number} {now?.Text}", LetsThrough = now is not { IsProblem: true } and not { CanUndo: true }
            };
        }
    }

    public void Open()
    {
        // It is there when there is something to say.
    }

    public void Close()
    {
        if (Window is not { } window || Now(window) is not { } now)
        {
            return;
        }

        if (now.IsMessage)
        {
            window.Controller.Dismiss();
        }
        else
        {
            _read.Add(now.Text);
        }
    }

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        if (Now(window) is not { } now)
        {
            return;
        }

        using (ui.Line())
        {
            ui.Text(now.Text, now.IsProblem ? ThemeColor.Problem : now.IsMessage ? ThemeColor.Text : ThemeColor.Muted);
            foreach (var measure in now.IsHint ? Measures(window.Controller) : [])
            {
                ui.Text(measure);
            }

            if (now.CanUndo && ui.Link("undo", Text("line.undo", "Undo")))
            {
                window.TakeBack();
            }
        }
    }

    // Nothing is said while something else has the keyboard, except what happened.
    private Said? Now(MapWindow window)
    {
        var map = window.Controller;
        var (message, isProblem, age) = map.Message;
        _number += age < _age ? 1 : 0; // The same words again are news.
        _age = age;
        if (map.State.IsGuided && !(isProblem && !double.IsPositiveInfinity(age)))
        {
            return null;
        }

        if (message.Length > 0 && !double.IsPositiveInfinity(age))
        {
            return new Said(message, isProblem || window.CanTakeBack ? 10 : 4) { IsMessage = true, IsProblem = isProblem, CanUndo = window.CanTakeBack };
        }

        if (map.State.Stage != null)
        {
            return null; // Whoever shows an example says what to do in it.
        }

        if (window.Start.IsOpen)
        {
            return null; // There is no view to draw in yet.
        }

        var isBusy = map.IsDragging || map.Transform.IsRunning;
        var use = map.Edit.IsOn ? "edit" : map.ActiveTool is { } tool && map.Tools is [var usual, ..] && tool != usual ? tool.Id : "";
        var walk = isBusy || use.Length > 0 ? null : map.Walk.Hint;
        use = walk != null ? "walk" : use;
        if (use != _use)
        {
            _use = use;
            _read.Clear();
        }

        if (walk != null)
        {
            return _read.Contains(walk) ? null : new Said(walk, 15);
        }

        if ((isBusy || use.Length > 0) && map.Hint is { Length: > 0 } hint && (isBusy || !_read.Contains(hint)))
        {
            return new Said(hint, isBusy ? null : 8) { IsHint = true };
        }

        return isBusy || use.Length > 0 ? null : FirstWords(map);
    }

    // Somebody who has built something before knows how.
    private Said? FirstWords(MapController map)
    {
        try
        {
            _hasBuilt ??= storage?.State.TryGet<bool>(Scope, Key, out var stored) == true && stored;
            if (_hasBuilt == false && map.Scene.Objects.Count > 0)
            {
                _hasBuilt = true;
                storage?.State.Set(Scope, Key, true);
            }
        }
        catch (Exception)
        {
            _hasBuilt ??= false; // Whoever cannot be remembered is new again the next time.
        }

        return _hasBuilt == true || map.Document.IsPrefab ? null
            : new Said(Text("line.begin", "Press {0} and drag in a view to draw a block. {1} finds everything else.",
                map.Keys.NameOf(MapKeys.ToolAction("block")), map.Keys.NameOf(MapKeys.Commander)), null);
    }

    private IEnumerable<string> Measures(MapController map)
    {
        if (map.SelectionBounds is { } box && box.Size.LengthSquared() > 0)
        {
            yield return Snapping.Metres(box.Size);
        }

        if (map.Cursor is { } cursor)
        {
            // The coordinate the view looks along is not known from the mouse.
            yield return string.Join("  ", Enumerable.Range(0, 3).Where(axis => axis != (int)map.View.Depth).Select(axis => $"{"xyz"[axis]} {cursor[axis]:0.00}"));
        }
    }

    /// <param name="Text">What it says.</param>
    /// <param name="Time">After how many seconds it goes, or null when it stays as long as it is true.</param>
    private sealed record Said(string Text, double? Time)
    {
        public bool IsMessage
        {
            get;
            init;
        }

        public bool IsHint
        {
            get;
            init;
        }

        public bool IsProblem
        {
            get;
            init;
        }

        public bool CanUndo
        {
            get;
            init;
        }
    }
}
