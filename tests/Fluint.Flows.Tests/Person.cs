//
// Person.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Numerics;
using System.Text.Json;
using Fluint.Layer.Input;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Vector2 = Fluint.Layer.Mathematics.Vector2;
using Vector3 = Fluint.Layer.Mathematics.Vector3;
using Assert = Xunit.Assert;

namespace Fluint.Flows.Tests;

/// <summary>Somebody at the flow panel with a mouse and a keyboard, but without a window. They know where a box is because it is in the file.</summary>
internal sealed class Person : IPanelUi
{
    private readonly FlowHost _host;
    private readonly IEditorPanel _panel;
    private int _disabled;
    private CanvasInput _input = CanvasInput.None;
    private Dictionary<string, IReadOnlyList<PanelMenuItem>> _menus = [];
    private int _personOnly;
    private (string Id, object? Value)? _use;

    public Person(FlowHost host, IEditorPanel? panel = null)
    {
        _host = host;
        _panel = panel ?? host.Packet.GetInstances().OfType<IEditorPanel>().Single(one => one.Id == "flow");
        Frame();
    }

    public Vector2 Size { get; set; } = new(1000, 700);

    /// <summary>Null when the mouse is not over the drawing.</summary>
    public Vector2? At { get; set; }

    public Paper Drawn { get; private set; } = new();

    public List<(string? Id, string Text, bool IsEnabled, bool IsPersonOnly)> Seen { get; } = [];

    public string All => string.Join('\n', Seen.Select(control => control.Text));

    /// <summary>What was in a menu on the frame on which it opened.</summary>
    public IReadOnlyList<PanelMenuItem> MenuOf(string id)
    {
        return _menus.GetValueOrDefault(id) ?? throw new InvalidOperationException($"The menu \"{id}\" did not open. Those did: {string.Join(", ", _menus.Keys)}.");
    }

    public bool HasMenu(string id)
    {
        return _menus.ContainsKey(id);
    }

    private FlowView View => _host.Workspace.Flows.View;

    public void Frame(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            Seen.Clear();
            Drawn = new Paper { Size = Size, Pointer = At, Input = _input };
            _panel.Draw(this);
        }
    }

    /// <summary>Uses a control. Its value is given to it like typed or chosen.</summary>
    public void Use(string id, object? value = null)
    {
        (_use, _menus) = ((id, value), []);
        Frame();
        Assert.True(_use == null, $"There is no control \"{id}\" that can be used. There are: {string.Join(", ", Seen.Where(control => control.IsEnabled).Select(control => control.Id))}");
        Frame();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The mouse
    // ---------------------------------------------------------------------------------------------------------

    public Vector2 OnScreen(Vector2 place)
    {
        var camera = View.Cameras[View.Path!];
        return (place - camera.Corner) * camera.Scale;
    }

    public FlowDrawing Drawing => _host.Packet.GetSingleton<IFlowEditor>().Look(View.Path!);

    public Vector2 On(string box, Func<FlowBoxShape, Vector2>? part = null)
    {
        var shape = FlowBoxShape.Of(Drawing.Flow, _host.Packet.GetSingleton<IFlowEditor>().Nodes)[box];
        return OnScreen(Drawing.Places[box] + (part?.Invoke(shape) ?? new Vector2(FlowBoxShape.Width / 2, 9)));
    }

    public Vector2 Input(string box, string port)
    {
        return On(box, shape => shape.InputAt(shape.Inputs.ToList().FindIndex(input => input.Name == port)));
    }

    public Vector2 Output(string box, string port)
    {
        return On(box, shape => shape.OutputAt(shape.Outputs.ToList().FindIndex(output => output.Name == port)));
    }

    public Vector2 Setting(string box, string setting)
    {
        return On(box, shape => new Vector2(FlowBoxShape.Width / 2, shape.SettingAt(shape.Settings.ToList().FindIndex(row => row.Name == setting)) + 7));
    }

    public void Move(Vector2 to, CanvasInput? input = null)
    {
        At = to;
        Frame(input ?? CanvasInput.None);
    }

    public void Click(Vector2 at, MouseButton button = MouseButton.Left, bool shift = false, bool isDouble = false)
    {
        _menus = [];
        Move(at);
        Frame(new CanvasInput { Pressed = button, Held = button, Shift = shift, IsDoubleClick = isDouble, HasKeyboard = true });
        Frame(new CanvasInput { Released = button, Shift = shift, HasKeyboard = true });
        Frame();
    }

    public void Drag(Vector2 from, Vector2 to, MouseButton button = MouseButton.Left, int steps = 5, Action? onTheWay = null)
    {
        _menus = [];
        Move(from);
        Frame(new CanvasInput { Pressed = button, Held = button, HasKeyboard = true });
        for (var i = 1; i <= steps; i++)
        {
            Move(from + (to - from) * (i / (float)steps), new CanvasInput { Held = button, HasKeyboard = true });
            onTheWay?.Invoke();
        }

        Frame(new CanvasInput { Released = button, HasKeyboard = true });
        Frame();
    }

    public void Press(Key key, bool command = false, bool shift = false)
    {
        _menus = [];
        Frame(new CanvasInput { Keys = [key], Command = command, Shift = shift, HasKeyboard = true });
        Frame();
    }

    public void Frame(CanvasInput input)
    {
        _input = input;
        Frame();
        _input = CanvasInput.None;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The controls
    // ---------------------------------------------------------------------------------------------------------

    public string Panel => _panel.Id;

    public JsonElement? State => null;

    public JsonElement? Note { get; set; }

    public bool IsContinuing => false;

    public bool HasKeyboard => false;

    public void Heading(string text, bool main = false, string? note = null)
    {
        Show(null, text);
    }

    public void Text(string text, ThemeColor color = ThemeColor.Text)
    {
        Show(null, text);
    }

    public bool Button(string id, string label, bool primary = false, string? hint = null, PanelIcon? icon = null)
    {
        return Show(id, label);
    }

    public bool Checkbox(string id, ref bool value, string? label = null, string? hint = null)
    {
        var isUsed = Show(id, label ?? id);
        value ^= isUsed;
        return isUsed;
    }

    public bool Number<T>(string id, ref T value, T? min = null, T? max = null, string? label = null, string? hint = null, T? step = null, string? unit = null) where T : struct, INumber<T>
    {
        return Take(id, ref value, number => T.CreateChecked(Convert.ToDouble(number)));
    }

    public (int Number, NumberChange Change)? Numbers(string id, IReadOnlyList<PanelNumber> numbers, string? label = null)
    {
        throw new NotSupportedException();
    }

    public IDisposable On(Vector2 center, float width)
    {
        throw new NotSupportedException();
    }

    public bool Vector(string id, ref Vector3 value, string? label = null, float? min = null, float step = 0.05f, string? unit = null, string? hint = null)
    {
        return Take(id, ref value, vector => (Vector3)vector!);
    }

    public bool Slider<T>(string id, ref T value, T min, T max, string? label = null, string? hint = null) where T : struct, INumber<T>
    {
        return Take(id, ref value, number => T.CreateChecked(Convert.ToDouble(number)));
    }

    public bool TextField(string id, ref string value, string? label = null, string? placeholder = null, bool whileTyping = false, string? hint = null, bool focus = false)
    {
        return Take(id, ref value, text => (string)text!);
    }

    public bool Compose(string id, ref string text, string? placeholder = null)
    {
        return Take(id, ref text, typed => (string)typed!);
    }

    public SearchKey Search(string id, ref string text, string? placeholder = null, bool focus = false, bool small = false)
    {
        return Take(id, ref text, typed => (string)typed!) ? SearchKey.Typed : SearchKey.None;
    }

    public bool Link(string id, string text, ThemeColor color = ThemeColor.Accent, string? hint = null)
    {
        return Show(id, text);
    }

    public bool Secret(string id, out string value, string? label = null, string? placeholder = null)
    {
        value = "";
        return Show(id, id);
    }

    public bool Choice(string id, ref string value, IReadOnlyList<string> choices, string? label = null, bool allowOther = false, string? placeholder = null, string? hint = null, bool open = false)
    {
        return Take(id, ref value, text => choices.Contains(text) || allowOther ? (string)text! : throw new InvalidOperationException($"\"{text}\" is no choice of {id}."));
    }

    public bool Color(string id, ref uint value, string? label = null, string? hint = null)
    {
        return Take(id, ref value, color => (uint)color!);
    }

    public bool Pictures(string id, ref string value, IReadOnlyList<PanelPicture> choices, string? label = null, int columns = 3)
    {
        return Take(id, ref value, text => (string)text!);
    }

    public bool List(string id, int count, Action<int> row, (int Row, string Reason)? reveal = null, float tile = 0)
    {
        for (var i = 0; i < count; i++)
        {
            row(i);
        }

        return false;
    }

    public RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null, RowLook? look = null)
    {
        var action = _use?.Value as RowAction? ?? RowAction.Select;
        return Show(id, label) ? action : RowAction.None;
    }

    public string? Menu(string id, bool open, Func<IReadOnlyList<PanelMenuItem>> items, string? search = null)
    {
        if (open)
        {
            _menus[id] = items();
        }

        if (_use is not { } use || !use.Id.StartsWith($"{id}.", StringComparison.Ordinal) || items().FirstOrDefault(item => $"{id}.{item.Id}" == use.Id) is not { IsEnabled: true } chosen)
        {
            return null;
        }

        _use = null;
        return chosen.Id;
    }

    public void Scroll(string id, Action content, Action below, string? end = null)
    {
        content();
        below();
    }

    public void Side(string id, float width, Action main, Action side)
    {
        main();
        side();
    }

    public void Offer(PanelDrag item)
    {
    }

    public PanelDrop? Accept(Func<PanelDrop, DropAnswer?> ask)
    {
        return null;
    }

    public IReadOnlyList<NodeAction> Nodes(string id, NodeGraph graph, NodeView view, NodeLive? live = null)
    {
        throw new NotSupportedException();
    }

    public void Canvas(string id, float height, Action<ICanvas> draw, string? description = null)
    {
        Show(null, description ?? "");
        draw(Drawn);
    }

    public IDisposable Columns(int count)
    {
        return new Scope(() => { });
    }

    public IDisposable Columns(params ReadOnlySpan<float> parts)
    {
        return new Scope(() => { });
    }

    public IDisposable Card(bool filled = false)
    {
        return new Scope(() => { });
    }

    public IDisposable Line()
    {
        return new Scope(() => { });
    }

    public IDisposable Disabled(bool when = true)
    {
        _disabled += when ? 1 : 0;
        return new Scope(() => _disabled -= when ? 1 : 0);
    }

    public IDisposable PersonOnly()
    {
        _personOnly++;
        return new Scope(() => _personOnly--);
    }

    private bool Take<T>(string id, ref T value, Func<object?, T> read)
    {
        var typed = _use?.Value;
        if (!Show(id, $"{id} = {value}"))
        {
            return false;
        }

        value = read(typed);
        return true;
    }

    private bool Show(string? id, string text)
    {
        Seen.Add((id, text, _disabled == 0, _personOnly > 0));
        if (id == null || _use?.Id != id || _disabled > 0)
        {
            return false;
        }

        _use = null;
        return true;
    }

    private sealed class Scope(Action end) : IDisposable
    {
        public void Dispose()
        {
            end();
        }
    }

    /// <summary>Remembers what was drawn on it.</summary>
    internal sealed class Paper : ICanvas
    {
        private static readonly ThemeValues Theme = new();

        public List<string> Texts { get; } = [];

        public int Lines { get; private set; }

        public int Curves { get; private set; }

        public List<(Vector2 From, Vector2 To, uint Color)> Fills { get; } = [];

        public Vector2 Size { get; init; }

        public Vector2? Pointer { get; init; }

        public CanvasInput Input { get; init; } = CanvasInput.None;

        public bool IsHeld => Input.Held == MouseButton.Left;

        public Vector2 Position => Vector2.Zero;

        public Vector2 Scale => Vector2.One;

        public void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f)
        {
            Lines++;
        }

        public void Curve(Vector2 from, Vector2 towards, Vector2 comingFrom, Vector2 to, CanvasColor color, float width = 1.5f)
        {
            Curves++;
        }

        public void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false)
        {
        }

        public void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color)
        {
        }

        public void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false)
        {
        }

        public void Label(Vector2 center, string text, CanvasColor color)
        {
            Texts.Add(text);
        }

        public void Fill(Vector2 from, Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0)
        {
            Fills.Add((from, to, color.In(Theme)));
        }

        public void Text(Vector2 at, string text, CanvasColor color, float size = 13)
        {
            Texts.Add(text);
        }

        public float WidthOf(string text, float size = 13)
        {
            return text.Length * size * 0.5f;
        }

        public void Image(Layer.Graphics.API.TextureView picture, Vector2 from, Vector2 to)
        {
        }
    }
}
