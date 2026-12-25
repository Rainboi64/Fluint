//
// NodeHand.cs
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
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.UI.Base.Panels.Nodes;

/// <summary>What is to be drawn beside the boxes because of what the hand does.</summary>
internal readonly record struct NodeScene(Vector2 Pointer, NodeHit Hover)
{
    /// <summary>The corners of the frame that selects.</summary>
    public (Vector2 From, Vector2 To)? Frame
    {
        get;
        init;
    }

    /// <summary>The wire at the hand: where it comes from, its colour, and whether it can be let go here.</summary>
    public (Vector2 From, bool IsOutput, uint Color, bool IsOrder, bool IsWrong)? Pulled
    {
        get;
        init;
    }

    /// <summary>The wire whose end is in the hand. It is not drawn.</summary>
    public NodeWire? Taken
    {
        get;
        init;
    }

    public (string Text, bool IsProblem)? Tip
    {
        get;
        init;
    }
}

/// <summary>A value that is being typed on a pin.</summary>
/// <param name="Box">Whose.</param>
/// <param name="Pin">The input.</param>
/// <param name="IsMenu">Whether it is chosen from a menu.</param>
internal sealed record NodeEntry(string Box, string Pin, bool IsMenu)
{
    /// <summary>For how many frames it is open.</summary>
    public int Age
    {
        get;
        set;
    }
}

/// <summary>Turns what the person does with the mouse, the touchpad and the keyboard into actions.</summary>
internal sealed class NodeHand(NodeSheet sheet, ILocalizationManager texts)
{
    // A press that moves less than this is a click.
    private const float Still = 3;
    private const float WheelStep = 0.88f;

    // A whole number changes by one for this many points.
    private const float WayPerWhole = 8;
    private const float Grid = 2;
    private static readonly TimeSpan TipAfter = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan SayFor = TimeSpan.FromSeconds(4);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private List<NodeAction> _actions = [];
    private Grip _grip;
    private bool _hasMoved;
    private bool _hasTyped;
    private NodeHit _hover = NodeHit.Nothing;
    private TimeSpan _hoverSince;
    private NodeWire? _instead;
    private double _number;
    private Dictionary<string, Vector2> _places = [];
    private Vector2 _pointer;
    private (Vector2 Center, float Scale, Vector2 Size)? _fitted;
    private bool _hasPointed;
    private Vector2 _pressedAt;
    private NodeHit _pressedOn = NodeHit.Nothing;
    private NodeEnd? _pulled;
    private (string Text, TimeSpan At)? _said;
    private HashSet<string> _selectedBefore = [];
    private NodeTarget _target = new(NodeHit.Nothing);
    private bool _wasSelected;

    private enum Grip
    {
        None,

        /// <summary>The whole drawing.</summary>
        Ground,
        Things,
        Frame,
        Wire,
        Value,
        Size,

        /// <summary>The press has done something already.</summary>
        Nothing
    }

    /// <summary>What would happen if the wire was let go here.</summary>
    private sealed record NodeTarget(NodeHit On, NodeWire? Wire = null, string? Problem = null);

    /// <summary>The value that is being typed, or null.</summary>
    public NodeEntry? Entry
    {
        get;
        set;
    }

    public NodeScene Scene
    {
        get;
        private set;
    }

    /// <summary>Follows the person for one frame.</summary>
    /// <param name="canvas">Where the drawing is.</param>
    /// <param name="view">What is seen and selected.</param>
    public List<NodeAction> Update(ICanvas canvas, NodeView view)
    {
        _actions = [];
        var input = canvas.Input;
        view.Size = canvas.Size;
        // Until the person looks somewhere, everything stays in sight, also when a panel beside it takes some of the space.
        if ((view.ShowsAll || _fitted is { } fitted && fitted.Size != view.Size && (fitted.Center, fitted.Scale) == (view.Center, view.Scale) && _grip == Grip.None) && canvas.Size is { X: > 40, Y: > 40 })
        {
            ShowAll(view);
        }

        view.Selected.RemoveWhere(id => !sheet.Has(id));
        view.Wire = view.Wire is { } known && sheet.Strands.Any(strand => strand.Ends == known) ? known : null;
        if (_grip != Grip.None && !IsStillThere())
        {
            Cancel(view); // Somebody else has taken away what the hand holds.
        }

        if (canvas.Pointer is { } pointer)
        {
            Look(pointer, input, view);
            var hover = _grip == Grip.None ? sheet.Find(pointer, view) : _hover;
            (_hover, _hoverSince) = (hover, hover == _hover && (pointer - _pointer).Length() < Still ? _hoverSince : _clock.Elapsed);
            if (input.Pressed is { } button && _grip == Grip.None)
            {
                Press(button, pointer, input, view);
            }

            if (_grip != Grip.None)
            {
                Move(pointer, input, view);
            }

            (_pointer, _hasPointed) = (pointer, true);
            view.Pointer = view.ToDrawing(pointer);
        }
        else if (_grip == Grip.None)
        {
            _hover = NodeHit.Nothing;
        }

        if (_grip != Grip.None && (input.Released != null || (input.Held == null && input.Pressed == null)))
        {
            Release(input, view);
        }

        foreach (var key in input.Keys)
        {
            Use(key, input, view);
        }

        Scene = SceneOf(canvas.Pointer, view);
        return _actions;
    }

    /// <summary>Says something at the mouse for a moment.</summary>
    private void Say(string text)
    {
        _said = (text, _clock.Elapsed);
    }

    private static void Look(Vector2 pointer, CanvasInput input, NodeView view)
    {
        if (input.Pan != default)
        {
            if (input.Command)
            {
                view.Zoom(MathF.Pow(1.01f, input.Pan.Y), pointer);
            }
            else
            {
                view.Center -= input.Pan / view.Scale;
            }
        }

        if (input.Zoom != 0)
        {
            view.Zoom(1 + input.Zoom, pointer);
        }

        if (input.Wheel != 0)
        {
            view.Zoom(MathF.Pow(WheelStep, -Math.Clamp(input.Wheel, -5, 5)), pointer);
        }
    }

    private void ShowAll(NodeView view)
    {
        view.ShowsAll = false;
        if (sheet.Bounds() is not var (from, to))
        {
            (view.Center, view.Scale) = (Vector2.Zero, 1);
            return;
        }

        var space = Vector2.Max(view.Size - new Vector2(48, 48), Vector2.One);
        var size = to - from;
        view.Scale = Math.Clamp(Math.Min(space.X / size.X, space.Y / size.Y), NodeView.Smallest, 1);
        view.Center = (from + to) / 2;
        _fitted = (view.Center, view.Scale, view.Size);
    }

    private bool IsStillThere()
    {
        return _grip switch
        {
            Grip.Things => _places.Keys.All(sheet.Has),
            Grip.Wire => _pulled is { } pulled && sheet.PinOf(pulled) != null,
            Grip.Value => sheet.Shapes.TryGetValue(_pressedOn.Box!, out var shape) && _pressedOn.Input < shape.Inputs.Length,
            Grip.Size => sheet.Has(_pressedOn.Frame!),
            _ => true
        };
    }

    private void Press(MouseButton button, Vector2 pointer, CanvasInput input, NodeView view)
    {
        _said = null;
        (_pressedAt, _pressedOn, _hasMoved, _pointer) = (pointer, _hover, false, pointer);
        if (button != MouseButton.Left)
        {
            _grip = Grip.Ground;
            return;
        }

        if (_hover.Wire is { } wire)
        {
            _grip = Grip.Nothing;
            if (input.Alt && !sheet.Graph.IsLocked)
            {
                _actions.Add(new NodeCut(wire));
            }
            else
            {
                view.Select(wire);
                _actions.Add(new NodeSelected());
            }

            return;
        }

        if (_hover.IsNothing)
        {
            if (input.IsDoubleClick)
            {
                _grip = Grip.Nothing;
                _actions.Add(new NodeWanted(view.ToDrawing(pointer)));
                return;
            }

            _selectedBefore = input.Shift || input.Command ? [.. view.Selected] : [];
            _grip = Grip.Frame;
            Select(view, [.. _selectedBefore]);
            return;
        }

        if (_hover.IsPin)
        {
            PressPin(sheet.EndOf(_hover), input);
            return;
        }

        if (input.IsDoubleClick && !_hover.IsValue)
        {
            _grip = Grip.Nothing;
            if (_hover.Box is { } opened)
            {
                _actions.Add(new NodeOpened(opened));
            }

            return;
        }

        var id = _hover.Box ?? _hover.Frame!;
        _wasSelected = view.Selected.Contains(id);
        if (!_wasSelected)
        {
            Select(view, input.Shift || input.Command ? [.. view.Selected, id] : [id]);
        }

        if (_hover.IsCorner && !sheet.Graph.IsLocked)
        {
            _grip = Grip.Size;
            return;
        }

        if (_hover.IsValue && NumberIn(_hover) is { } number && !sheet.Graph.IsLocked)
        {
            (_grip, _number, _hasTyped) = (Grip.Value, number, false);
            return;
        }

        _grip = Grip.Things;
        _places = view.Selected.Concat(view.Selected.Where(one => sheet.Frame(one) != null).SelectMany(sheet.InFrame)).Distinct().ToDictionary(one => one, sheet.PlaceOf);
    }

    /// <summary>A wire that leads to an input is taken along by its end. Everywhere else a new one begins.</summary>
    private void PressPin(NodeEnd end, CanvasInput input)
    {
        if (sheet.Graph.IsLocked)
        {
            _grip = Grip.Nothing;
            return;
        }

        var wire = end.IsOutput ? null : sheet.WireTo(end);
        if (input.Alt)
        {
            _grip = Grip.Nothing;
            _actions.AddRange(sheet.Strands.Where(strand => strand.Ends.From == end || strand.Ends.To == end).Select(strand => new NodeCut(strand.Ends)));
            return;
        }

        _grip = Grip.Wire;
        // Many wires of the order can lead to one place, so there it is not clear which one is meant.
        _instead = wire != null && sheet.PinOf(end)?.IsOrder != true ? wire : null;
        _pulled = _instead?.From ?? end;
        _target = new NodeTarget(NodeHit.Nothing);
    }

    private void Move(Vector2 pointer, CanvasInput input, NodeView view)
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
                view.Center -= (isFirst ? way : pointer - _pointer) / view.Scale;
                break;
            case Grip.Things when !sheet.Graph.IsLocked:
                var from = _places[_pressedOn.Box ?? _pressedOn.Frame!];
                var by = Rounded(from + way / view.Scale) - from;
                foreach (var (id, place) in _places)
                {
                    sheet.Moved[id] = place + by;
                }

                break;
            case Grip.Size:
                var size = sheet.Frame(_pressedOn.Frame!)!.Size + way / view.Scale;
                sheet.Resized = (_pressedOn.Frame!, Vector2.Max(Rounded(size), new Vector2(80, 50)));
                break;
            case Grip.Frame:
                Select(view, [.. _selectedBefore, .. sheet.In(_pressedAt, pointer, view)]);
                break;
            case Grip.Wire:
                Aim(sheet.Find(pointer, view));
                break;
            case Grip.Value:
                DragNumber(way.X, input);
                break;
        }
    }

    private void Release(CanvasInput input, NodeView view)
    {
        var grip = _grip;
        _grip = Grip.None;
        switch (grip)
        {
            case Grip.Ground when !_hasMoved:
                Ask(view);
                break;
            case Grip.Things when _hasMoved:
                var moves = sheet.Moved.Where(moved => sheet.Has(moved.Key) && (sheet.Box(moved.Key)?.Position ?? sheet.Frame(moved.Key)!.Position) != moved.Value)
                    .ToDictionary(moved => moved.Key, moved => moved.Value);
                sheet.LetGo();
                if (moves.Count > 0)
                {
                    _actions.Add(new NodeMoved(moves));
                }

                break;
            case Grip.Size when sheet.Resized is { } resized:
                sheet.LetGo();
                _actions.Add(new NodeResized(resized.Frame, resized.Size));
                break;
            case Grip.Things or Grip.Value when !_hasMoved:
                Click(input, view);
                break;
            case Grip.Wire when _hasMoved:
                Connect(view);
                break;
            case Grip.Wire:
                Select(view, [_pressedOn.Box!]);
                break;
        }

        (_pulled, _instead, _target) = (null, null, new NodeTarget(NodeHit.Nothing));
    }

    private void Click(CanvasInput input, NodeView view)
    {
        var id = _pressedOn.Box ?? _pressedOn.Frame!;
        if (input.Shift || input.Command)
        {
            if (_wasSelected)
            {
                Select(view, [.. view.Selected.Where(one => one != id)]);
            }

            return;
        }

        Select(view, [id]);
        if (!_pressedOn.IsValue || sheet.Graph.IsLocked)
        {
            return;
        }

        var pin = sheet.Shapes[id].Inputs[_pressedOn.Input];
        var now = pin.Json ?? pin.Value!.Default;
        if (pin.Value!.Kind == ValueKind.Truth)
        {
            _actions.Add(new NodeTyped(id, pin.Id, now == "true" ? "false" : "true"));
        }
        else
        {
            Entry = new NodeEntry(id, pin.Id, pin.Value.Kind == ValueKind.Choice);
        }
    }

    private void Cancel(NodeView view)
    {
        if (_grip == Grip.Frame)
        {
            Select(view, [.. _selectedBefore]);
        }

        sheet.Moved.Clear();
        sheet.Resized = null;
        (_grip, _pulled, _instead) = (_grip == Grip.None ? Grip.None : Grip.Nothing, null, null);
    }

    private double? NumberIn(NodeHit hit)
    {
        var pin = sheet.Shapes[hit.Box!].Inputs[hit.Input];
        return pin.Value is { Kind: ValueKind.Number or ValueKind.WholeNumber } info
               && double.TryParse(pin.Json ?? info.Default, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    private void DragNumber(float way, CanvasInput input)
    {
        var pin = sheet.Shapes[_pressedOn.Box!].Inputs[_pressedOn.Input];
        if (pin.Value is not { } info)
        {
            return;
        }

        var isWhole = info.Kind == ValueKind.WholeNumber;
        var step = PanelValues.StepOf(info, _number) * (input.Shift ? 10 : input.Alt && !isWhole ? 0.1 : 1);
        var number = Math.Clamp(_number + Math.Round(way / (isWhole ? WayPerWhole : 1)) * step, info.Min ?? double.MinValue, info.Max ?? double.MaxValue);
        var json = (isWhole ? Math.Round(number) : Math.Round(number, 6)).ToString(CultureInfo.InvariantCulture);
        if (json != (pin.Json ?? info.Default))
        {
            _actions.Add(new NodeTyped(_pressedOn.Box!, pin.Id, json, _hasTyped));
            _hasTyped = true;
        }
    }

    /// <summary>Finds out what happens when the wire is let go here. Asked only when it is at something else.</summary>
    private void Aim(NodeHit at)
    {
        at = at with { IsValue = false, Wire = null, Frame = null, IsCorner = false };
        if (at == _target.On || _pulled is not { } pulled)
        {
            return;
        }

        _target = new NodeTarget(at);
        if (at.Box is not { } id)
        {
            return;
        }

        // On a pin that one is meant, and anywhere else on a box the first that it fits to.
        if (at.IsPin && sheet.EndOf(at) is var end && end.IsOutput != pulled.IsOutput)
        {
            _target = Try(pulled, end, at);
            return;
        }

        var pins = pulled.IsOutput ? sheet.Box(id)!.Inputs : sheet.Box(id)!.Outputs;
        var color = sheet.PinOf(pulled)!.Color;
        NodeTarget? refused = null;
        foreach (var pin in pins.Where(pin => pin.IsOrder == sheet.PinOf(pulled)!.IsOrder)
                     .OrderBy(pin => pulled.IsOutput && sheet.WireTo(new NodeEnd(id, pin.Id, false)) != null && !pin.IsOrder).ThenBy(pin => pin.IsQuiet).ThenBy(pin => pin.Color != color))
        {
            var target = Try(pulled, new NodeEnd(id, pin.Id, !pulled.IsOutput), at);
            if (target.Problem == null)
            {
                _target = target;
                return;
            }

            refused ??= target;
        }

        _target = refused ?? new NodeTarget(at, null, id == pulled.Box ? null
            : pulled.IsOutput ? Text("no_input", "Nothing here takes this wire.") : Text("no_output", "Nothing here gives something for this wire."));
    }

    private NodeTarget Try(NodeEnd pulled, NodeEnd end, NodeHit at)
    {
        var wire = pulled.IsOutput ? new NodeWire(pulled, end) : new NodeWire(end, pulled);
        var problem = sheet.PinOf(pulled)?.IsOrder != sheet.PinOf(end)?.IsOrder
            ? Text("order", "A white wire says what comes next, and a coloured one carries a value. They do not fit to each other.")
            : _instead == wire ? null : sheet.Graph.WhyNot?.Invoke(wire.From, wire.To);
        return new NodeTarget(at, wire, problem);
    }

    private void Connect(NodeView view)
    {
        if (_target.On.Box == null)
        {
            _actions.Add(_instead is { } wire ? new NodeCut(wire) : new NodePulled(_pulled!.Value, Rounded(view.ToDrawing(_pointer))));
        }
        else if (_target.Problem is { } problem)
        {
            Say(problem);
        }
        else if (_target.Wire is { } wire && wire != _instead)
        {
            _actions.Add(new NodeConnected(wire, _instead));
        }
    }

    private void Ask(NodeView view)
    {
        if (_pressedOn.Wire is { } wire)
        {
            view.Select(wire);
            _actions.Add(new NodeSelected());
        }
        else if ((_pressedOn.Box ?? _pressedOn.Frame) is not { } id)
        {
            Select(view, []);
        }
        else if (!view.Selected.Contains(id))
        {
            Select(view, [id]);
        }

        _actions.Add(new NodeAsked(view.ToDrawing(_pressedAt)));
    }

    private void Select(NodeView view, string[] things)
    {
        var isNew = view.Wire != null || !view.Selected.SetEquals(things);
        view.Select(things);
        // A click on what is selected already says it again: something else may have been selected elsewhere since then.
        if (isNew || !_actions.Exists(action => action is NodeSelected))
        {
            _actions.Add(new NodeSelected());
        }
    }

    private void Use(Key key, CanvasInput input, NodeView view)
    {
        if (key == Key.Escape)
        {
            if (_grip != Grip.None)
            {
                Cancel(view);
            }
            else
            {
                _said = null;
                Select(view, []);
            }

            return;
        }

        if (_grip != Grip.None)
        {
            return;
        }

        Vector2? at = _hasPointed ? view.ToDrawing(_pointer) : null;
        switch (key)
        {
            case Key.Tab when !input.Shift && view.Selected.Count == 1 && sheet.Box(view.Selected.First()) != null:
                _actions.Add(new NodeOpened(view.Selected.First()));
                return;
            case Key.Space:
                _actions.Add(new NodeWanted(at));
                return;
            case Key.F when !input.Command:
                ShowAll(view);
                return;
            case Key.A when input.Command:
                Select(view, [.. sheet.Shapes.Keys, .. sheet.Graph.Frames.Select(frame => frame.Id)]);
                return;
        }

        NodeOrder? order = (key, input.Command, input.Shift) switch
        {
            (Key.Tab, _, _) => NodeOrder.Leave,
            (Key.Delete or Key.Backspace, _, _) or (Key.X, false, _) => NodeOrder.Delete,
            (Key.Z, true, true) or (Key.Y, true, _) => NodeOrder.Redo,
            (Key.Z, true, false) => NodeOrder.Undo,
            (Key.C, true, _) => NodeOrder.Copy,
            (Key.X, true, _) => NodeOrder.Cut,
            (Key.V, true, _) => NodeOrder.Paste,
            (Key.D, true, _) => NodeOrder.Duplicate,
            (Key.C, false, _) => NodeOrder.Frame,
            _ => null
        };
        if (order is { } wanted)
        {
            _actions.Add(new NodeOrdered(wanted, at));
        }
    }

    private NodeScene SceneOf(Vector2? pointer, NodeView view)
    {
        var scene = new NodeScene(pointer ?? _pointer, _hover);
        if (_grip == Grip.Frame && _hasMoved)
        {
            return scene with { Frame = (_pressedAt, _pointer) };
        }

        if (_grip == Grip.Wire && _hasMoved && _pulled is { } pulled && sheet.PinOf(pulled) is { } pin)
        {
            var from = view.ToScreen(sheet.PlaceOf(pulled.Box) + (sheet.Shapes[pulled.Box].PlaceOf(pulled) ?? Vector2.Zero));
            var tip = _target.Problem is { } problem ? (problem, true)
                : _target.Wire is { } wire ? (NameOf(pulled.IsOutput ? wire.To : wire.From), false)
                : _target.On.Box != null ? null
                : _instead != null ? (Text("let_go.cut", "Let go to take the wire away"), false) : ((string, bool)?)(Text("let_go.add", "Let go to add a box here"), false);
            return scene with { Pulled = (from, pulled.IsOutput, pin.Color, pin.IsOrder, _target.Problem != null), Taken = _instead, Tip = tip };
        }

        if (_said is { } said)
        {
            if (_clock.Elapsed - said.At < SayFor)
            {
                return scene with { Tip = (said.Text, true) };
            }

            _said = null;
        }

        return _grip == Grip.None && Entry == null && pointer != null && _clock.Elapsed - _hoverSince > TipAfter && TipOf(_hover) is { } text ? scene with { Tip = text } : scene;
    }

    private (string Text, bool IsProblem)? TipOf(NodeHit hit)
    {
        if (hit.Box is not { } id || sheet.Box(id) is not { } box)
        {
            return null;
        }

        if (hit.IsPin || hit.IsValue)
        {
            return sheet.PinOf(sheet.EndOf(hit))?.Hint is { Length: > 0 } about ? (about, false) : null;
        }

        return box.Problem is { } problem ? ($"{problem.Text}\n{box.Hint}".TrimEnd(), problem.IsError) : box.Hint is { Length: > 0 } hint ? (hint, false) : null;
    }

    private string NameOf(NodeEnd end)
    {
        var label = sheet.PinOf(end)?.Label;
        return string.IsNullOrEmpty(label) ? sheet.Box(end.Box)!.Title : $"{sheet.Box(end.Box)!.Title}: {label}";
    }

    private string Text(string name, string english)
    {
        return texts.Fetch($"nodes.{name}", english);
    }

    private static Vector2 Rounded(Vector2 place)
    {
        return new Vector2(MathF.Round(place.X / Grid) * Grid, MathF.Round(place.Y / Grid) * Grid);
    }
}
