//
// Hand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Flows.Panel;

/// <summary>A menu that the mouse or a key has asked for.</summary>
internal enum FlowMenu
{
    None,
    Add,
    Things,
    Choice,
    Setting
}

/// <summary>What the person does on the drawing with the mouse, the touchpad and the keyboard.</summary>
internal sealed class Hand(Board board, Sheet sheet, Player player, Source source, ILocalizationManager? texts)
{
    // A press that moves less than this is a click.
    private const float Still = 3;
    private const float WheelStep = 0.88f;

    // A whole number jumps, so it needs a longer way than one with digits after the point.
    private const float WayPerWhole = 8;
    private static readonly TimeSpan TipAfter = TimeSpan.FromMilliseconds(350);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Grip _grip;
    private bool _hasMoved;
    private Hit _hover;
    private TimeSpan _hoverSince;
    private double _number;
    private Dictionary<string, Vector2> _places = [];
    private Vector2 _pointer;
    private Vector2 _pressedAt;
    private Hit _pressedOn;
    private End? _pulled;
    private HashSet<string> _selectedBefore = [];
    private (Hit On, string? From, string? To, string? Problem) _target;
    private bool _wasSelected;

    /// <summary>Where the menu was opened, in the drawing. A new box goes there. Null when nobody has pointed anywhere.</summary>
    private Vector2? _menuAt;

    private End? _menuPulled;
    private (string Box, ValueInfo Setting)? _menuSetting;
    private FlowMenu _wanted;

    private enum Grip
    {
        None,

        /// <summary>The whole drawing.</summary>
        Ground,
        Boxes,
        Frame,
        Wire,
        Value,

        /// <summary>The press has done something already.</summary>
        Nothing
    }

    /// <summary>The menu that should open now. Asked once per frame.</summary>
    public FlowMenu TakeMenu()
    {
        var wanted = _wanted;
        _wanted = FlowMenu.None;
        return wanted;
    }

    /// <summary>Forgets what was begun, because another flow is shown now.</summary>
    public void LetGo()
    {
        board.Moved.Clear();
        (_grip, _pulled, _hover) = (Grip.None, null, default);
    }

    // ---------------------------------------------------------------------------------------------------------
    // One frame
    // ---------------------------------------------------------------------------------------------------------

    public void Update(ICanvas canvas)
    {
        var input = canvas.Input;
        sheet.Resize(canvas.Size);
        if (canvas.Pointer is { } pointer)
        {
            Look(pointer, input);
            var hover = _grip == Grip.None ? sheet.Find(pointer) : _hover;
            (_hover, _hoverSince) = (hover, hover == _hover ? _hoverSince : _clock.Elapsed);
            if (input.Pressed is { } button && _grip == Grip.None)
            {
                Press(button, pointer, input);
            }

            if (_grip != Grip.None)
            {
                Move(pointer, input);
            }

            _pointer = pointer;
        }
        else if (_grip == Grip.None)
        {
            _hover = default;
        }

        if (_grip != Grip.None && (input.Released != null || input.Held == null && input.Pressed == null))
        {
            Release(input);
        }

        foreach (var key in input.Keys)
        {
            Use(key, input);
        }

        // Going inside of a box shows another flow at once.
        if (board.Drawing != null)
        {
            sheet.Resize(canvas.Size);
            sheet.Now = SceneOf(canvas.Pointer);
        }
    }

    private void Look(Vector2 pointer, CanvasInput input)
    {
        if (input.Pan != default)
        {
            if (input.Command)
            {
                sheet.Zoom(MathF.Pow(1.01f, input.Pan.Y), pointer);
            }
            else
            {
                sheet.Slide(input.Pan);
            }
        }

        if (input.Zoom != 0)
        {
            sheet.Zoom(1 + input.Zoom, pointer);
        }

        if (input.Wheel != 0)
        {
            sheet.Zoom(MathF.Pow(WheelStep, -Math.Clamp(input.Wheel, -5, 5)), pointer);
        }
    }

    private void Press(MouseButton button, Vector2 pointer, CanvasInput input)
    {
        board.Forget();
        (_pressedAt, _pressedOn, _hasMoved, _pointer) = (pointer, _hover, false, pointer);
        if (button != MouseButton.Left)
        {
            _grip = Grip.Ground;
            return;
        }

        if (_hover.Box is not { } name)
        {
            board.Wire = _hover.Wire?.Ends;
            if (_hover.Wire != null)
            {
                board.View.Selected.Clear();
                _grip = Grip.Nothing;
            }
            else if (input.IsDoubleClick)
            {
                _grip = Grip.Nothing;
                Ask(FlowMenu.Add, sheet.ToPlace(pointer));
            }
            else
            {
                _selectedBefore = input.Shift || input.Command ? [.. board.View.Selected] : [];
                board.Select(_selectedBefore.ToList());
                _grip = Grip.Frame;
            }

            return;
        }

        if (_hover.IsPort)
        {
            var shape = board.Shapes[name];
            _pulled = _hover.Output >= 0 ? new End(name, shape.Outputs[_hover.Output].Name, true) : new End(name, shape.Inputs[_hover.Input].Name, false);
            _grip = Grip.Wire;
            return;
        }

        if (input.IsDoubleClick && _hover.Row < 0)
        {
            _grip = Grip.Nothing;
            GoInto(name);
            return;
        }

        _wasSelected = board.View.Selected.Contains(name);
        board.Wire = null;
        if (!_wasSelected && !input.Shift && !input.Command)
        {
            board.Select([name]);
        }

        board.View.Selected.Add(name);
        if (_hover.Row >= 0 && NumberIn(_hover) is { } number)
        {
            (_grip, _number) = (Grip.Value, number);
            return;
        }

        _grip = Grip.Boxes;
        _places = board.View.Selected.ToDictionary(box => box, board.PlaceOf);
    }

    private void Move(Vector2 pointer, CanvasInput input)
    {
        var way = pointer - _pressedAt;
        if (!_hasMoved && way.Length() < Still)
        {
            return;
        }

        var isFirst = !_hasMoved;
        _hasMoved = true;
        switch (_grip)
        {
            case Grip.Ground:
                sheet.Slide(isFirst ? way : pointer - _pointer);
                break;
            case Grip.Boxes:
                // The box at the mouse goes onto the grid, and the others stay as they are to it.
                var from = _places[_pressedOn.Box!];
                var by = Board.Rounded(from + way / sheet.Camera.Scale) - from;
                foreach (var (box, place) in _places)
                {
                    board.Moved[box] = place + by;
                }

                board.Route();
                break;
            case Grip.Frame:
                board.Select(_selectedBefore.Concat(sheet.In(_pressedAt, pointer)));
                break;
            case Grip.Wire:
                Aim(sheet.Find(pointer));
                break;
            case Grip.Value:
                DragNumber(way.X, input, !isFirst);
                break;
        }
    }

    private void Release(CanvasInput input)
    {
        var grip = _grip;
        _grip = Grip.None;
        switch (grip)
        {
            case Grip.Ground when !_hasMoved:
                AskAt(_pressedOn);
                break;
            case Grip.Boxes when _hasMoved:
                var moves = board.Moved.Where(moved => board.Drawing!.Places.GetValueOrDefault(moved.Key) != moved.Value)
                    .Select(FlowChange (moved) => new MoveFlowBox(moved.Key, moved.Value)).ToList();
                board.Moved.Clear();
                if (!board.Do(moves) || moves.Count == 0)
                {
                    board.Route();
                }

                break;
            case Grip.Boxes or Grip.Value when !_hasMoved:
                Click(_pressedOn, input);
                break;
            case Grip.Wire when _hasMoved:
                Connect();
                break;
            case Grip.Wire when !_hasMoved:
                board.Select([_pressedOn.Box!]);
                break;
        }

        _pulled = null;
        _target = default;
    }

    private void Click(Hit on, CanvasInput input)
    {
        if (input.Shift || input.Command)
        {
            if (_wasSelected)
            {
                board.View.Selected.Remove(on.Box!);
            }

            return;
        }

        board.Select([on.Box!]);
        if (on.Row < 0 || board.Drawing!.Damage != null)
        {
            return;
        }

        var setting = board.Shapes[on.Box!].Settings[on.Row];
        var now = board.ValueOf(on.Box, setting.Name) ?? setting.Default;
        if (setting.Kind == ValueKind.Truth && now is "true" or "false")
        {
            board.Set(on.Box, setting.Name, now == "true" ? "false" : "true", false);
        }
        else if (ChoicesOf(setting) != null)
        {
            _menuSetting = (on.Box!, setting);
            Ask(FlowMenu.Choice, null);
        }
    }

    private void Cancel()
    {
        if (_grip == Grip.Frame)
        {
            board.Select(_selectedBefore);
        }

        board.Moved.Clear();
        board.Route();
        (_grip, _pulled, _target) = (_grip == Grip.None ? Grip.None : Grip.Nothing, null, default);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Numbers on a box
    // ---------------------------------------------------------------------------------------------------------

    private double? NumberIn(Hit hit)
    {
        var setting = board.Shapes[hit.Box!].Settings[hit.Row];
        return setting.Kind is ValueKind.Number or ValueKind.WholeNumber
               && double.TryParse(board.ValueOf(hit.Box, setting.Name) ?? setting.Default, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private void DragNumber(float way, CanvasInput input, bool isContinuing)
    {
        var shape = board.Shapes[_pressedOn.Box!];
        if (_pressedOn.Row >= shape.Settings.Count)
        {
            return; // Somebody has changed the box meanwhile.
        }

        var setting = shape.Settings[_pressedOn.Row];
        var isWhole = setting.Kind == ValueKind.WholeNumber;
        var step = PanelValues.StepOf(setting, _number) * (input.Shift ? 10 : input.Alt && !isWhole ? 0.1 : 1);
        var steps = Math.Round(way / (isWhole ? WayPerWhole : 1));
        var number = Math.Clamp(_number + steps * step, setting.Min ?? double.MinValue, setting.Max ?? double.MaxValue);
        var json = (isWhole ? Math.Round(number) : Math.Round(number, 6)).ToString(CultureInfo.InvariantCulture);
        if (json != board.ValueOf(_pressedOn.Box, setting.Name))
        {
            board.Set(_pressedOn.Box, setting.Name, json, isContinuing);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Wires
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Finds out what happens when the wire is let go here. Asked only when it is at something else.</summary>
    private void Aim(Hit at)
    {
        at = at with { Row = -1, Wire = null };
        if (at == _target.On || _pulled is not { } pulled)
        {
            return;
        }

        _target = (at, null, null, null);
        if (at.Box is not { } name)
        {
            return;
        }

        var shape = board.Shapes[name];
        var port = pulled.IsOutput
            ? at.Input >= 0 ? shape.Inputs[at.Input].Name : shape.Info is { } takes ? board.PortFor(takes, pulled)?.Name ?? shape.Inputs.FirstOrDefault()?.Name : null
            : at.Output >= 0 ? shape.Outputs[at.Output].Name : shape.Info is { } gives ? board.PortFor(gives, pulled)?.Name ?? shape.Outputs.FirstOrDefault()?.Name : null;
        if (port == null)
        {
            _target.Problem = name == pulled.Box ? null
                : pulled.IsOutput ? texts.Text("no_input", "\"{0}\" takes nothing.", name) : texts.Text("no_output", "\"{0}\" gives nothing.", name);
            return;
        }

        var (mine, other) = ($"{pulled.Box}.{pulled.Port}", $"{name}.{port}");
        (_target.From, _target.To) = pulled.IsOutput ? (mine, other) : (other, mine);
        _target.Problem = board.Editor.WhyNot(board.Drawing!.Flow, _target.From, _target.To);
    }

    private void Connect()
    {
        if (_target.On.Box == null)
        {
            // Onto free ground: what could go on from here?
            _menuPulled = _pulled;
            Ask(FlowMenu.Add, sheet.ToPlace(_pointer), true);
        }
        else if (_target.Problem is { } problem)
        {
            board.Say(problem, true);
        }
        else if (_target is { From: { } from, To: { } to })
        {
            board.Do(new ConnectFlow(from, to));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Keys
    // ---------------------------------------------------------------------------------------------------------

    private void Use(Key key, CanvasInput input)
    {
        if (key == Key.Escape)
        {
            if (_grip != Grip.None)
            {
                Cancel();
            }
            else
            {
                board.Select([]);
                board.Forget();
            }

            return;
        }

        if (_grip != Grip.None || board.Drawing == null)
        {
            return;
        }

        switch (key)
        {
            case Key.Tab when input.Shift || board.Chosen == null:
                // At the outermost one there is nowhere to go. The button above the drawing leads to the list of all.
                if (board.View.Trail.Count > 1)
                {
                    board.GoTo(board.View.Trail.Count - 2);
                    LetGo();
                }

                break;
            case Key.Tab:
                GoInto(board.Chosen!.Name);
                break;
            case Key.Delete or Key.Backspace or Key.X when !input.Command:
                board.Remove();
                break;
            case Key.Space:
                Ask(FlowMenu.Add, _pointer == default ? null : sheet.ToPlace(_pointer));
                break;
            case Key.F when !input.Command:
                sheet.ShowAll();
                break;
            case Key.Z when input.Command && input.Shift:
                board.Redo();
                break;
            case Key.Z when input.Command:
                board.Undo();
                break;
            case Key.Y when input.Command:
                board.Redo();
                break;
            case Key.A when input.Command:
                board.Select(board.Shapes.Keys.ToList());
                break;
            case Key.C when input.Command:
                board.Copy();
                break;
            case Key.X when input.Command:
                board.Copy();
                board.Remove();
                break;
            case Key.V when input.Command:
                board.Paste(_pointer == default ? null : sheet.ToPlace(_pointer));
                break;
            case Key.D when input.Command:
                Duplicate();
                break;
        }
    }

    public void Duplicate()
    {
        // What was copied before stays copied.
        var copied = board.View.Copied;
        board.Copy();
        board.Paste(null);
        board.View.Copied = copied;
    }

    /// <summary>Goes inside of a box: into its boxes, or into its code.</summary>
    public void GoInto(string name)
    {
        if (board.Drawing!.Flow.Find(name) is not { } box)
        {
            return;
        }

        if (!box.IsFlow)
        {
            var (text, isProblem) = source.Open(box.Node, board.Editor.Nodes.GetValueOrDefault(box.Node));
            board.Say(text, isProblem);
            return;
        }

        board.GoInto(box);
        LetGo();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Menus
    // ---------------------------------------------------------------------------------------------------------

    private void Ask(FlowMenu menu, Vector2? at, bool isPulled = false)
    {
        (_wanted, _menuAt, _menuPulled) = (menu, at, isPulled ? _menuPulled : null);
    }

    private void AskAt(Hit on)
    {
        if (on is { Box: { } name, Row: >= 0 })
        {
            board.Select([name]);
            _menuSetting = (name, board.Shapes[name].Settings[on.Row]);
            Ask(FlowMenu.Setting, null);
            return;
        }

        if (on.Wire is { } wire)
        {
            board.Select([]);
            board.Wire = wire.Ends;
        }
        else if (on.Box is { } box)
        {
            board.Wire = null;
            if (!board.View.Selected.Contains(box))
            {
                board.Select([box]);
            }
        }
        else
        {
            board.Select([]);
        }

        Ask(FlowMenu.Things, sheet.ToPlace(_pressedAt));
    }

    /// <summary>All boxes, or for a wire that was let go on free ground only those that it can lead to.</summary>
    public IReadOnlyList<PanelMenuItem> Boxes()
    {
        var pulled = Board.IsForAgent ? null : _menuPulled;
        var fitting = board.Editor.Nodes.Values.Where(node => node.Name != board.Drawing!.Path && (pulled == null || board.PortFor(node, pulled.Value) != null))
            .OrderBy(node => node.IsFlow).ThenBy(node => node.Name, StringComparer.Ordinal).ToList();
        return [.. fitting.Select((node, i) => new PanelMenuItem(node.Name, node.IsFlow ? FlowFiles.NameOf(node.Name) : node.Name, StartsGroup: i > 0 && node.IsFlow && !fitting[i - 1].IsFlow) { Hint = node.Description })];
    }

    public void Add(string node)
    {
        var isAgent = Board.IsForAgent;
        board.Add(node, isAgent ? null : _menuAt, isAgent ? null : _menuPulled);
        _menuPulled = null;
    }

    /// <summary>What can be done with what is selected.</summary>
    public IReadOnlyList<PanelMenuItem> Things()
    {
        var (hasBoxes, hasWire) = (board.View.Selected.Count > 0, board.Wire != null);
        var items = new List<PanelMenuItem>();
        if (board.Chosen is { } box)
        {
            items.Add(box.IsFlow ? new PanelMenuItem("inside", texts.Text("inside", "Go inside"), "Tab") : new PanelMenuItem("code", texts.Text("code", "Open its code"), "Tab", IsPersonOnly: true));
        }

        if (!hasBoxes && !hasWire)
        {
            items.Add(new PanelMenuItem("add", texts.Text("add", "Add a box"), "Space", !Board.IsForAgent) { Hint = texts.Text("add.hint", "Or type a part of its name after pressing Space.") });
        }

        items.Add(new PanelMenuItem("copy", texts.Text("copy", "Copy"), With("C"), hasBoxes));
        items.Add(new PanelMenuItem("paste", texts.Text("paste", "Paste"), With("V"), board.View.Copied.Count > 0));
        items.Add(new PanelMenuItem("duplicate", texts.Text("duplicate", "Duplicate"), With("D"), hasBoxes));
        items.Add(new PanelMenuItem("gather", texts.Text("gather", "Make a box of these"), "", hasBoxes));
        items.Add(new PanelMenuItem("delete", hasWire ? texts.Text("cut", "Cut the wire") : texts.Text("delete", "Delete"), "Del", hasBoxes || hasWire, true));
        return items;
    }

    private static string With(string key)
    {
        return $"{(OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl")}+{key}";
    }

    public void Do(string thing)
    {
        switch (thing)
        {
            case "inside" or "code" when board.Chosen is { } box:
                GoInto(box.Name);
                break;
            case "add":
                Ask(FlowMenu.Add, _menuAt);
                break;
            case "copy":
                board.Copy();
                break;
            case "paste":
                board.Paste(Board.IsForAgent ? null : _menuAt);
                break;
            case "duplicate":
                Duplicate();
                break;
            case "gather":
                board.Gather(null);
                break;
            case "delete":
                board.Remove();
                break;
        }
    }

    /// <summary>What a setting can be set to when it is one of several words, or null.</summary>
    public IReadOnlyList<string>? ChoicesOf(ValueInfo setting)
    {
        return setting.ChoicesFrom == FlowBoxShape.LayerChoices ? [.. board.Drawing!.Flow.Grid?.Layers.Select(layer => layer.Name) ?? []] : setting.Choices;
    }

    public IReadOnlyList<PanelMenuItem> Choices()
    {
        return Board.IsForAgent || _menuSetting is not { } menu ? [] : [.. (ChoicesOf(menu.Setting) ?? []).Select(choice => new PanelMenuItem(choice, choice))];
    }

    public void Choose(string choice)
    {
        if (_menuSetting is { } menu)
        {
            board.Set(menu.Box, menu.Setting.Name, PanelValues.JsonOf(menu.Setting, choice), false);
        }
    }

    /// <summary>Where a setting gets its value from. Whoever cannot open this menu writes "$name" with flow-edit.</summary>
    public IReadOnlyList<PanelMenuItem> Origins()
    {
        if (Board.IsForAgent || _menuSetting is not { } menu || board.Drawing is not { } drawing)
        {
            return [];
        }

        var now = board.ValueOf(menu.Box, menu.Setting.Name);
        List<PanelMenuItem> items =
        [
            new("default", texts.Text("default", "Back to {0}", menu.Setting.Default is { } json ? PanelValues.TextOf(json) : "-"), "", now != null),
            new("lift", texts.Text("lift", "Make it a setting of the flow"), "", now?.StartsWith("\"$", StringComparison.Ordinal) != true, true)
        ];
        items.AddRange(drawing.Flow.Settings.Select(setting => new PanelMenuItem($"${setting.Key}", texts.Text("use", "Use \"{0}\" of the flow", setting.Key), "", now != $"\"${setting.Key}\"")));
        return items;
    }

    public void Take(string origin)
    {
        if (_menuSetting is not { } menu)
        {
            return;
        }

        if (origin == "default")
        {
            board.Set(menu.Box, menu.Setting.Name, null, false);
        }
        else if (origin == "lift")
        {
            board.Lift(menu.Box, menu.Setting);
        }
        else
        {
            board.Set(menu.Box, menu.Setting.Name, $"\"{origin}\"", false);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is shown of it
    // ---------------------------------------------------------------------------------------------------------

    private Scene SceneOf(Vector2? pointer)
    {
        var scene = new Scene { Pointer = pointer ?? _pointer, Hover = _hover };
        if (_grip == Grip.Frame && _hasMoved)
        {
            return scene with { Frame = (_pressedAt, _pointer) };
        }

        if (_grip == Grip.Wire && _hasMoved && _pulled is { } pulled && board.Shapes.TryGetValue(pulled.Box, out var shape))
        {
            var ports = pulled.IsOutput ? shape.Outputs : shape.Inputs;
            var index = Math.Max(ports.ToList().FindIndex(port => port.Name == pulled.Port), 0);
            var start = sheet.ToScreen(board.PlaceOf(pulled.Box) + (pulled.IsOutput ? shape.OutputAt(index) : shape.InputAt(index)));
            var tip = _target.Problem is { } problem ? (problem, true)
                : _target is { From: { } from, To: { } to } ? ($"{from} > {to}", false)
                : _target.On.Box == null ? (texts.Text("let_go", "Let go to add a box here"), false) : ((string, bool)?)null;
            return scene with { Pulled = (start, _pointer, pulled.IsOutput, _target.Problem != null), Tip = tip };
        }

        return _grip == Grip.None && pointer != null && _clock.Elapsed - _hoverSince > TipAfter && TipOf(_hover) is { } text ? scene with { Tip = (text, false) } : scene;
    }

    private string? TipOf(Hit hit)
    {
        if (hit.Wire is { } wire)
        {
            var kind = texts.NameOf(wire.Kind);
            var status = player.StatusOf(wire);
            return $"{wire.Ends.From} > {wire.Ends.To}\n{kind}" + (status == null ? "" : "\n" + texts.Text("wire.live", "{0} in the last tick, {1} in all", status.Last, status.Total)
                                                                                     + (status.Value is { } value ? "\n" + texts.Text("wire.value", "One of the last had the value {0}", Math.Round(value, 6)) : ""));
        }

        if (hit.Box is not { } name || !board.Shapes.TryGetValue(name, out var shape))
        {
            return null;
        }

        if (hit.IsPort)
        {
            var port = hit.Input >= 0 ? shape.Inputs[hit.Input] : shape.Outputs[hit.Output];
            return $"{port.Name}: {(port.When ? texts.Text("kind.when", "a signal, anything will do") : texts.NameOf(port.Kind))}\n{port.Description}".TrimEnd()
                   + (port.Everything ? "\n" + texts.Text("port.everything", "It gets everything there is, without a wire.") : "") + (port.Later ? "\n" + texts.Text("port.later", "What comes out here comes later, so a wire may lead back.") : "");
        }

        if (hit.Row >= 0 && hit.Row < shape.Settings.Count)
        {
            var setting = shape.Settings[hit.Row];
            return $"{setting.Title}\n{setting.Description}";
        }

        var problem = board.Wrong.GetValueOrDefault(name);
        return (problem == null ? "" : $"{problem.Message} {problem.Hint}".TrimEnd() + "\n")
               + $"{(shape.Box.IsFlow ? FlowFiles.NameOf(shape.Box.Node) : shape.Box.Node)}\n{shape.Info?.Description ?? texts.Text("missing", "Nobody knows this box now. Its module or its file is missing.")}".TrimEnd();
    }
}
