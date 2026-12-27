//
// FakeUi.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Numerics;
using System.Text.Json;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;

namespace Fluint.Chat.Tests;

/// <summary>A person who reads a panel and uses one control of it. The commands for panels cannot do that here: they are agents.</summary>
/// <param name="use">The id of the control, or null to only look.</param>
/// <param name="value">What is typed or chosen.</param>
/// <param name="key">What is pressed in a search field after the value is in it. None types only.</param>
internal sealed class FakeUi(string? use = null, string? value = null, SearchKey key = SearchKey.None) : IPanelUi
{
    private int _disabled;
    private int _personOnly;

    public List<(string? Id, string Text, bool IsEnabled, bool IsPersonOnly)> Seen { get; } = [];

    public bool IsUsed { get; private set; }

    public string All => string.Join('\n', Seen.Select(control => control.Text));

    public string Panel => "";

    public JsonElement? State => null;

    public JsonElement? Note { get; set; }

    public bool IsContinuing => false;

    public bool HasKeyboard => false;

    public void Heading(string text, bool main = false, string? note = null)
    {
        Show(null, text);
    }

    public void Title(string text)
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

    public bool Checkbox(string id, ref bool isOn, string? label = null, string? hint = null)
    {
        var isUsed = Show(id, label ?? id);
        isOn ^= isUsed;
        return isUsed;
    }

    public bool Choice(string id, ref string chosen, IReadOnlyList<string> choices, string? label = null, bool allowOther = false, string? placeholder = null,
        string? hint = null, bool open = false)
    {
        var isUsed = Show(id, chosen);
        chosen = isUsed ? choices.Single(choice => choice == value) : chosen;
        return isUsed;
    }

    public bool Compose(string id, ref string text, string? placeholder = null)
    {
        var isUsed = Show(id, text);
        text = isUsed ? value! : text;
        return isUsed;
    }

    public SearchKey Search(string id, ref string text, string? placeholder = null, bool focus = false, bool small = false)
    {
        var isUsed = Show(id, text);
        var isTyped = isUsed && value != null && value != text;
        text = isTyped ? value! : text;
        return isTyped ? SearchKey.Typed : isUsed ? key : SearchKey.None;
    }

    public bool Link(string id, string text, ThemeColor color = ThemeColor.Accent, string? hint = null)
    {
        return Show(id, text);
    }

    public bool Secret(string id, out string typed, string? label = null, string? placeholder = null)
    {
        var isUsed = Show(id, label ?? id);
        typed = isUsed ? value! : "";
        return isUsed;
    }

    public void Scroll(string id, Action content, Action below, string? end = null)
    {
        content();
        below();
    }

    public IDisposable Card(bool filled = false)
    {
        return new Scope(() => { });
    }

    public void Side(string id, float width, Action main, Action side, bool first = false)
    {
        main();
        side();
    }

    public IDisposable Columns(int count)
    {
        return new Scope(() => { });
    }

    public IDisposable Columns(params ReadOnlySpan<float> parts)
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

    public bool Number<T>(string id, ref T number, T? min = null, T? max = null, string? label = null, string? hint = null, T? step = null, string? unit = null)
        where T : struct, INumber<T>
    {
        throw new NotSupportedException();
    }

    public bool Slider<T>(string id, ref T number, T min, T max, string? label = null, string? hint = null) where T : struct, INumber<T>
    {
        throw new NotSupportedException();
    }

    public (int Number, NumberChange Change)? Numbers(string id, IReadOnlyList<PanelNumber> numbers, string? label = null)
    {
        throw new NotSupportedException();
    }

    public IDisposable On(Layer.Mathematics.Vector2 center, float width)
    {
        throw new NotSupportedException();
    }

    public bool Vector(string id, ref Layer.Mathematics.Vector3 vector, string? label = null, float? min = null, float step = 0.05f, string? unit = null,
        string? hint = null)
    {
        throw new NotSupportedException();
    }

    public bool TextField(string id, ref string text, string? label = null, string? placeholder = null, bool whileTyping = false, string? hint = null,
        bool focus = false)
    {
        var isUsed = Show(id, text);
        text = isUsed ? value! : text;
        return isUsed;
    }

    public bool Color(string id, ref uint color, string? label = null, string? hint = null)
    {
        throw new NotSupportedException();
    }

    public bool Pictures(string id, ref string chosen, IReadOnlyList<PanelPicture> choices, string? label = null, int columns = 3)
    {
        throw new NotSupportedException();
    }

    public bool List(string id, int count, Action<int> row, (int Row, string Reason)? reveal = null, float tile = 0)
    {
        throw new NotSupportedException();
    }

    public RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null, RowLook? look = null)
    {
        return Show(id, label) ? RowAction.Select : RowAction.None;
    }

    public string? Menu(string id, bool open, Func<IReadOnlyList<PanelMenuItem>> items, string? search = null)
    {
        throw new NotSupportedException();
    }

    public void Offer(PanelDrag item)
    {
        throw new NotSupportedException();
    }

    public PanelDrop? Accept(Func<PanelDrop, DropAnswer?> ask)
    {
        throw new NotSupportedException();
    }

    public IReadOnlyList<NodeAction> Nodes(string id, NodeGraph graph, NodeView view, IReadOnlyDictionary<string, float>? touched = null)
    {
        throw new NotSupportedException();
    }

    public void Canvas(string id, float height, Action<ICanvas> draw, string? description = null)
    {
        throw new NotSupportedException();
    }

    // True when this is the control that is used.
    private bool Show(string? id, string text)
    {
        Seen.Add((id, text, _disabled == 0, _personOnly > 0));
        var isUsed = id != null && id == use && _disabled == 0;
        IsUsed |= isUsed;
        return isUsed;
    }

    private sealed class Scope(Action end) : IDisposable
    {
        public void Dispose()
        {
            end();
        }
    }
}
