//
// FlowPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Modularity;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Flows.Panel;

/// <summary>Where a person draws flows: boxes, wires and their settings, and what goes through them while they run.</summary>
/// <remarks>
///     It has no knowledge of its own about flows. What is there and what is allowed says <see cref="IFlowEditor" />, and what is open is
///     in <see cref="FlowDesk.View" />, so that the panel can be replaced while it is on the screen.
/// </remarks>
public sealed class FlowPanel : IEditorPanel, IDisposable
{
    public const string PanelId = "flow";

    private const float StripWidth = 250;

    private readonly Board _board;
    private readonly Hand _hand;
    private readonly Player _player;
    private readonly IVirtualFileSystem? _project;
    private readonly Sheet _sheet;
    private readonly Source _source;
    private readonly Strip _strip;
    private readonly ILocalizationManager? _texts;
    private string _name = "";
    private string? _shown;

    public FlowPanel(LevelWorkspace workspace, IFlowEditor editor, IFlowRunner runner, ILevelEditor? levels = null, IVirtualFileSystem? project = null, IModuleWorkshop? workshop = null,
        ILocalizationManager? texts = null)
    {
        (_project, _texts) = (project, texts);
        _board = new Board(workspace, editor);
        _player = new Player(workspace, _board, runner, levels, texts);
        _source = new Source(workshop, texts);
        _sheet = new Sheet(_board, _player, texts);
        _hand = new Hand(_board, _sheet, _player, _source, texts);
        _strip = new Strip(_board, _hand, _player, texts);
    }

    public string Id => PanelId;

    public string Title => _texts.Text("title", "Flow");

    public void Dispose()
    {
        _source.Dispose();
    }

    public void Draw(IPanelUi ui)
    {
        _board.Update();
        if (_board.Drawing == null)
        {
            DrawAll(ui);
            return;
        }

        if (_shown != _board.Drawing.Path)
        {
            _shown = _board.Drawing.Path;
            _hand.LetGo();
        }

        DrawWay(ui);
        if (_board.Drawing is not { } drawing)
        {
            return; // Somebody went out to the list.
        }

        _player.Update();
        _player.Draw(ui);
        DrawMessages(ui, drawing);
        ui.Side("parts", StripWidth, () => ui.Canvas("drawing", 0, canvas =>
        {
            _hand.Update(canvas);
            if (_board.Drawing != null)
            {
                _sheet.Draw(canvas);
            }
        }, Describe(drawing)), () => _strip.Draw(ui));
        DrawMenus(ui);
    }

    private void DrawMenus(IPanelUi ui)
    {
        if (_board.Drawing == null)
        {
            return;
        }

        // After the drawing, so that Esc and a click elsewhere only close the menu.
        var wanted = _hand.TakeMenu();
        if (ui.Menu("add", wanted == FlowMenu.Add, _hand.Boxes, _texts.Text("add.search", "Find a box")) is { } node)
        {
            _hand.Add(node);
        }

        if (ui.Menu("menu", wanted == FlowMenu.Things, _hand.Things) is { } thing)
        {
            _hand.Do(thing);
        }

        if (ui.Menu("choice", wanted == FlowMenu.Choice, _hand.Choices) is { } choice)
        {
            _hand.Choose(choice);
        }

        if (ui.Menu("setting", wanted == FlowMenu.Setting, _hand.Origins) is { } origin)
        {
            _hand.Take(origin);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Above the drawing
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The way inside, each step a button that leads back to it, and what is done with the whole drawing.</summary>
    private void DrawWay(IPanelUi ui)
    {
        using (ui.Line())
        {
            var trail = _board.View.Trail;
            if (ui.Button("way.all", _texts.Text("all", "Flows"), hint: _texts.Text("all.hint", "All flows of the project.")))
            {
                trail.Clear();
                _board.Select([]);
                _board.Update();
                return;
            }

            for (var i = 0; i < trail.Count; i++)
            {
                ui.Text(">", ThemeColor.Faint);
                if (ui.Button($"way.{i}", trail[i].Box ?? FlowFiles.NameOf(trail[i].Path), hint: trail[i].Path) && i < trail.Count - 1)
                {
                    _board.GoTo(i);
                    _hand.LetGo();
                    break;
                }
            }

            var drawing = _board.Drawing!;
            ui.Text("  ");
            using (ui.Disabled(drawing.Damage != null))
            {
                using (ui.Disabled(drawing.Undo.Count == 0))
                {
                    if (ui.Button("undo", _texts.Text("undo", "Undo"), hint: drawing.Undo.LastOrDefault() is { } last ? $"{last.Label} ({last.By})" : null))
                    {
                        _board.Undo();
                    }
                }

                using (ui.Disabled(drawing.Redo.Count == 0))
                {
                    if (ui.Button("redo", _texts.Text("redo", "Redo"), hint: drawing.Redo.LastOrDefault() is { } next ? $"{next.Label} ({next.By})" : null))
                    {
                        _board.Redo();
                    }
                }

                if (ui.Button("tidy", _texts.Text("tidy", "Tidy up"), hint: _texts.Text("tidy.hint", "Puts the boxes in order, from left to right.")) && _board.Do(new TidyFlow()))
                {
                    _sheet.ShowAll();
                }
            }

            if (ui.Button("show_all", _texts.Text("show_all", "Show all"), hint: "F"))
            {
                _sheet.ShowAll();
            }
        }
    }

    private void DrawMessages(IPanelUi ui, FlowDrawing drawing)
    {
        if (drawing.Damage is { } damage)
        {
            ui.Text(_texts.Text("damage", "The file cannot be read now. This is the last flow that could be, and nothing is written until the file is right again. {0}", damage), ThemeColor.Problem);
        }

        if (_board.Message is { } message)
        {
            ui.Text(message.Text, message.IsProblem ? ThemeColor.Problem : ThemeColor.Muted);
        }
        else if (_source.Last is { } report)
        {
            ui.Text(report.Text, report.IsProblem ? ThemeColor.Problem : ThemeColor.Muted);
        }
        else if (drawing.Problems.FirstOrDefault(problem => problem.IsError) is { } problem)
        {
            // The box is marked, and what is written about it is here, because it can be out of sight.
            ui.Text($"{(problem.Box.Length > 0 ? $"{problem.Box}: " : "")}{problem.Message} {problem.Hint}".TrimEnd(), ThemeColor.Problem);
        }
    }

    private string Describe(FlowDrawing drawing)
    {
        return _texts.Text("drawing", "{0} with {1} boxes and {2} wires. flow-show tells all about it, and flow-edit changes it.", drawing.Path, drawing.Flow.Boxes.Length, _board.Strands.Count);
    }

    // ---------------------------------------------------------------------------------------------------------
    // When none is open
    // ---------------------------------------------------------------------------------------------------------

    private void DrawAll(IPanelUi ui)
    {
        ui.Heading(_texts.Text("all.title", "Flows of this project"), true);
        if (_board.Message is { IsProblem: true } message)
        {
            ui.Text(message.Text, ThemeColor.Problem);
        }

        if (_project == null)
        {
            ui.Text(_texts.Text("no_project", "No project is open."), ThemeColor.Muted);
            return;
        }

        if (ui.TextField("new", ref _name, _texts.Text("new", "New flow"), _texts.Text("new.name", "Its name, then Enter")) && _name.Trim().Length > 0)
        {
            var path = FlowFiles.PathFor(_name);
            if (_board.Try(() => _board.Editor.Make(path, Board.By)))
            {
                _name = "";
                Open(path);
                return;
            }
        }

        var flows = _board.Editor.Nodes.Values.Where(node => node.IsFlow).OrderBy(node => node.Name, StringComparer.Ordinal).ToList();
        if (flows.Count == 0)
        {
            ui.Text(_texts.Text("none", "There is none yet. A flow is made of boxes and wires, and does something in a level: it moves, builds, or grows."), ThemeColor.Muted);
        }

        ui.List("flows", flows.Count, i =>
        {
            if (ui.Row($"flow.{flows[i].Name}", FlowFiles.NameOf(flows[i].Name), hint: $"{flows[i].Name}\n{flows[i].Description}") is RowAction.Select or RowAction.Activate)
            {
                Open(flows[i].Name);
            }
        });
    }

    private void Open(string path)
    {
        _board.View.Trail.Clear();
        _board.View.Trail.Add(new FlowPlace(path));
        _board.Select([]);
        _board.Forget();
        _board.Update();
    }
}
