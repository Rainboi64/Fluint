//
// ScriptPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Panel;

/// <summary>Where a person draws scripts, and sees what is wrong with them.</summary>
/// <remarks>
///     It has no knowledge of its own about scripts. What is there and what is allowed says <see cref="IScriptEditor" />, how it is drawn is
///     <see cref="IPanelUi.Nodes" />, and what is open is in <see cref="ScriptDesk.View" />, so that the panel can be replaced while it is on the screen.
///     What is selected is shown by <see cref="ScriptDetails" /> in the Details panel.
/// </remarks>
public sealed class ScriptPanel : IEditorPanel
{
    public const string PanelId = "script";

    private const float PartsWidth = 150;

    // Long enough to look up from something else.
    private static readonly TimeSpan GlowFor = TimeSpan.FromSeconds(4);

    private readonly Board _board;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Hand _hand;
    private readonly Parts _parts;
    private readonly IVirtualFileSystem? _project;
    private readonly ILocalizationManager? _texts;
    private readonly WheelOffers _wheel;
    private string _name = "";
    private ScriptDrawing? _seen;
    private ScriptPlace? _shown;
    private TimeSpan _since;

    public ScriptPanel(LevelWorkspace workspace, IScriptEditor editor, IVirtualFileSystem? project = null, ILocalizationManager? texts = null)
    {
        (_project, _texts) = (project, texts);
        _board = new Board(workspace, editor);
        var offers = new Offers(_board, texts);
        _hand = new Hand(_board, offers, texts);
        _wheel = new WheelOffers(_board, _hand, offers, texts);
        _parts = new Parts(_board, texts);
    }

    public string Id => PanelId;

    public string Title => _texts.Text("title", "Script");

    public WheelOffer? WheelOf(string panel)
    {
        return _wheel.Offer();
    }

    public IReadOnlyList<PanelAction> ActionsOf(string panel)
    {
        return [.. _hand.Actions()];
    }

    public void Draw(IPanelUi ui)
    {
        _board.Update();
        if (_board.Drawing == null)
        {
            DrawAll(ui);
            return;
        }

        if (_shown != _board.View.Place)
        {
            _shown = _board.View.Place;
            _hand.LetGo();
        }

        DrawBar(ui);
        if (_board.Drawing is not { } drawing)
        {
            return; // Somebody went out to the list.
        }

        DrawMessages(ui, drawing);
        ui.Side("parts", PartsWidth, () =>
        {
            _hand.Do(ui.Nodes("drawing", _board.Editor.Graph(drawing, _board.Function), _board.Seen, Touched(drawing)));
            if (_board.Drawing != null)
            {
                _hand.Accept(ui);
            }
        }, () => _parts.Draw(ui));
        _hand.Draw(ui);
    }

    /// <summary>The boxes that somebody else has just changed.</summary>
    private Dictionary<string, float> Touched(ScriptDrawing drawing)
    {
        if (_seen?.Version != drawing.Version || _seen.Path != drawing.Path)
        {
            // What was there when it was opened is no news.
            _since = _seen?.Path == drawing.Path ? _clock.Elapsed : -GlowFor;
            _seen = drawing;
        }

        var fresh = 1 - (float)((_clock.Elapsed - _since) / GlowFor);
        if (fresh <= 0 || drawing.Undo.LastOrDefault() is not { } last || last.By == Board.Person)
        {
            return [];
        }

        return drawing.Script.Boxes.Where(box => box.In == _board.Function && drawing.Touched.Contains(ScriptReading.LabelOf(box.In, box.Name))).ToDictionary(box => box.Name, _ => fresh, StringComparer.Ordinal);
    }

    /// <summary>The way inside, each step a button that leads back to it.</summary>
    private void DrawBar(IPanelUi ui)
    {
        using (ui.Line())
        {
            var trail = _board.View.Trail;
            if (ui.Button("way.all", _texts.Text("all", "Scripts"), hint: _texts.Text("all.hint", "All scripts of the project.")))
            {
                _board.GoTo(-1);
                return;
            }

            for (var i = 0; i < trail.Count; i++)
            {
                ui.Text(">", ThemeColor.Faint);
                if (ui.Button($"way.{i}", trail[i].Function.Length > 0 ? trail[i].Function : ScriptFiles.TitleOf(trail[i].Path), hint: trail[i].Path))
                {
                    if (i == trail.Count - 1)
                    {
                        _board.Select(); // The script itself, for the Details.
                    }

                    _board.GoTo(i);
                    break;
                }
            }
        }
    }

    private void DrawMessages(IPanelUi ui, ScriptDrawing drawing)
    {
        if (drawing.Damage is { } damage)
        {
            ui.Text(_texts.Text("damage", "The file cannot be read now. This is the last script that could be, and nothing is written until the file is right again. {0}", damage), ThemeColor.Problem);
        }

        if (_board.Message is { } message)
        {
            ui.Text(message.Text, message.IsProblem ? ThemeColor.Problem : ThemeColor.Muted);
        }

        // What is wrong with a box that is drawn here is written at the box.
        var prefix = _board.Function.Length == 0 ? "" : $"{_board.Function}/";
        if (drawing.Problems.Where(problem => problem.IsError).FirstOrDefault(problem => problem.Box.Length == 0 || _board.BoxOf(problem.Box.StartsWith(prefix, StringComparison.Ordinal) ? problem.Box[prefix.Length..] : problem.Box) == null) is { } elsewhere)
        {
            ui.Text($"{(elsewhere.Box.Length > 0 ? $"{elsewhere.Box}: " : "")}{elsewhere.Message} {elsewhere.Hint}".TrimEnd(), ThemeColor.Problem);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // When none is open
    // ---------------------------------------------------------------------------------------------------------

    private void DrawAll(IPanelUi ui)
    {
        ui.Heading(_texts.Text("all.title", "Scripts of this project"), true);
        if (_board.Message is { IsProblem: true } message)
        {
            ui.Text(message.Text, ThemeColor.Problem);
        }

        if (_project == null)
        {
            ui.Text(_texts.Text("no_project", "No project is open."), ThemeColor.Muted);
            return;
        }

        if (ui.TextField("new", ref _name, _texts.Text("new", "New script"), _texts.Text("new.name", "Its name, then Enter")) && _name.Trim().Length > 0)
        {
            var path = ScriptFiles.PathFor(_name.Trim());
            if (_board.Try(() => _board.Editor.Make(path, Board.By)))
            {
                _name = "";
                _board.Open(path);
                return;
            }
        }

        var scripts = ScriptFiles.In(_project).OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToList();
        if (scripts.Count == 0)
        {
            ui.Text(_texts.Text("none", "There is none yet. A script is made of boxes and wires, and says what a material looks like at every point."), ThemeColor.Muted);
        }

        ui.List("scripts", scripts.Count, i =>
        {
            if (ui.Row($"script.{scripts[i].Path}", ScriptFiles.TitleOf(scripts[i].Path), hint: scripts[i].Path) is RowAction.Select or RowAction.Activate)
            {
                _board.Open(scripts[i].Path);
            }
        });
    }
}
