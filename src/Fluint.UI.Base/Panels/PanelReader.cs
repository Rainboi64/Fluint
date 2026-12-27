//
// PanelReader.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels.Nodes;

namespace Fluint.UI.Base.Panels;

/// <summary>What an agent wants to do to one control: give it a value, or press it when <paramref name="Value" /> is null.</summary>
/// <param name="Drop">What the agent drops on the control instead, or null.</param>
internal sealed record PanelInput(string Control, string? Value, RowAction Action = RowAction.Select, PanelDrop? Drop = null);

/// <summary>
///     Draws a panel into a list instead of onto the screen. It uses no ImGui, so it works for a panel that is not visible and
///     cannot disturb one that is.
/// </summary>
/// <remarks>
///     An input is given to its control in the middle of this, exactly where a person's input would arrive. The rules are
///     checked at that moment, against the control as it is then and not as the agent has seen it earlier.
/// </remarks>
internal sealed class PanelReader(string panel, ILocalizationManager language, Func<IPanelLayout?> layout, PanelInput? input = null)
    : PanelRules(panel, language, layout), IPanelUi
{
    private readonly List<PanelControl> _controls = [];
    private readonly string _panel = panel;

    // Where the control that was shown last is among all of them. For a list that is not the end.
    private int _last;

    public IReadOnlyList<PanelControl> Controls => _controls;

    /// <summary>Why the input was not used. Null when it was.</summary>
    public string? Refusal
    {
        get;
        private set;
    } = input == null ? null : $"There is no control \"{input.Control}\" in the panel \"{panel}\" now. Read the panel again.";

    // An agent gives one value and does not drag.
    public bool IsContinuing => false;

    public bool HasKeyboard => false;

    public void Heading(string text, bool main = false, string? note = null)
    {
        _controls.Add(new PanelControl(PanelControlKind.Heading, null, text) { Hint = note });
    }

    public void Title(string text)
    {
        _controls.Add(new PanelControl(PanelControlKind.Heading, null, text));
    }

    public void Text(string text, ThemeColor color = ThemeColor.Text)
    {
        _controls.Add(new PanelControl(PanelControlKind.Text, null, text));
    }

    public bool Button(string id, string label, bool primary = false, string? hint = null, PanelIcon? icon = null)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.Button, id, label) { Hint = hint });
        Last = control.Kind;
        return IsPressed(control);
    }

    public bool Checkbox(string id, ref bool value, string? label = null, string? hint = null)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.Checkbox, id, LabelOf(id, label)) { Value = value, Hint = hint });
        if (TextFor(control) is not { } text)
        {
            return false;
        }

        if (!bool.TryParse(text, out var wanted))
        {
            return Refuse($"\"{text}\" is not true or false.");
        }

        return Take(ref value, wanted);
    }

    public bool Number<T>(string id, ref T value, T? min = null, T? max = null, string? label = null, string? hint = null, T? step = null,
        string? unit = null) where T : struct, INumber<T>
    {
        return Number(PanelControlKind.Number, id, ref value, min, max, LabelOf(id, label), hint, unit);
    }

    public bool Vector(string id, ref Layer.Mathematics.Vector3 value, string? label = null, float? min = null, float step = 0.05f, string? unit = null,
        string? hint = null)
    {
        var text = LabelOf(id, label);
        if (Numbers(id, PartsOf(id, value, text, min, step, unit, hint), text) is not var (axis, change))
        {
            return false;
        }

        value[axis] = change.Of(value[axis]);
        return true;
    }

    public (int Number, NumberChange Change)? Numbers(string id, IReadOnlyList<PanelNumber> numbers, string? label = null)
    {
        Claim(id);
        (int, NumberChange)? used = null;
        for (var i = 0; i < numbers.Count; i++)
        {
            var number = numbers[i];
            Claim(number.Id, number.Min, number.Max);
            var control = Add(new PanelControl(PanelControlKind.Number, number.Id, number.Label)
            {
                Value = number.Value, Min = number.Min, Max = number.Max, Unit = number.Unit,
                Hint = number.Value != null ? number.Hint : $"The things it belongs to have different ones. A number sets all, +1 or *2 changes each.{(number.Hint is { } hint ? " " + hint : "")}"
            });
            if (TextFor(control) is not { } text)
            {
                continue;
            }

            if (!NumberChange.TryParse(text, number.Unit, out var change))
            {
                Refuse($"\"{text}\" is not a number.");
            }
            else if (number.Value is not { } value)
            {
                (Refusal, used) = (null, (i, change));
            }
            else if (IsWithin(change.Of(value), number.Min, number.Max))
            {
                Refusal = null;
                used = change.Of(value).Equals(value) ? null : (i, change);
            }
        }

        return used;
    }

    public bool Slider<T>(string id, ref T value, T min, T max, string? label = null, string? hint = null) where T : struct, INumber<T>
    {
        return Number(PanelControlKind.Slider, id, ref value, min, max, LabelOf(id, label), hint, null);
    }

    public bool TextField(string id, ref string value, string? label = null, string? placeholder = null, bool whileTyping = false,
        string? hint = null, bool focus = false)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.TextField, id, LabelOf(id, label)) { Value = value, Hint = hint ?? placeholder });
        return TextFor(control) is { } text && IsOneLine(text) && Take(ref value, text);
    }

    public bool Compose(string id, ref string text, string? placeholder = null)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.TextField, id, LabelOf(id, null)) { Value = text, Hint = placeholder });
        if (TextFor(control) is not { } wanted || !IsOneLine(wanted))
        {
            return false;
        }

        Take(ref text, wanted);
        return true;
    }

    public SearchKey Search(string id, ref string text, string? placeholder = null, bool focus = false, bool small = false)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.TextField, id, LabelOf(id, null)) { Value = text, Hint = placeholder });
        return TextFor(control) is { } wanted && IsOneLine(wanted) && Take(ref text, wanted) ? SearchKey.Typed : SearchKey.None;
    }

    public bool Link(string id, string text, ThemeColor color = ThemeColor.Accent, string? hint = null)
    {
        return Button(id, text, hint: hint);
    }

    public bool Secret(string id, out string value, string? label = null, string? placeholder = null)
    {
        Claim(id);
        value = "";
        using (PersonOnly())
        {
            // For the refusal: this never returns a text here.
            TextFor(Add(new PanelControl(PanelControlKind.TextField, id, LabelOf(id, label)) { Hint = placeholder }));
        }

        return false;
    }

    public bool Choice(string id, ref string value, IReadOnlyList<string> choices, string? label = null, bool allowOther = false,
        string? placeholder = null, string? hint = null, bool open = false)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.Choice, id, LabelOf(id, label))
        {
            Value = value, Choices = [.. choices], AllowsOther = allowOther, Hint = hint ?? placeholder
        });
        if (TextFor(control) is not { } text)
        {
            return false;
        }

        if (!allowOther && !choices.Contains(text))
        {
            return Refuse($"\"{text}\" is not one of the choices: {string.Join(", ", choices)}.");
        }

        return IsOneLine(text) && Take(ref value, text);
    }

    public bool Color(string id, ref uint value, string? label = null, string? hint = null)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.Color, id, LabelOf(id, label)) { Value = WriteColor(value), Hint = hint });
        if (TextFor(control) is not { } text)
        {
            return false;
        }

        return TryReadColor(text, out var wanted) ? Take(ref value, wanted) : Refuse($"\"{text}\" is not a colour. Write it as #RRGGBB, for example #B79CF0.");
    }

    public bool Pictures(string id, ref string value, IReadOnlyList<PanelPicture> choices, string? label = null, int columns = 3)
    {
        return Choice(id, ref value, [.. choices.Select(choice => choice.Value)], label,
            hint: string.Join("; ", choices.Where(choice => choice.Hint != null).Select(choice => $"{choice.Value}: {choice.Hint}")) is { Length: > 0 } hints ? hints : null);
    }

    public bool List(string id, int count, Action<int> row, (int Row, string Reason)? reveal = null, float tile = 0)
    {
        Claim(id);
        var isPressed = IsPressed(Add(new PanelControl(PanelControlKind.List, id, LabelOf(id, null)) { Value = (double)count }));
        var list = _last;
        using (OutsideOfColumns())
        {
            for (var i = 0; i < count; i++)
            {
                row(i);
            }
        }

        (_last, Last) = (list, PanelControlKind.List);
        return isPressed;
    }

    public RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null, RowLook? look = null)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.Row, id, label)
        {
            Depth = depth, IsSelected = selected, IsExpanded = expanded, Hint = hint, Look = look
        });
        Last = control.Kind;
        if (!IsPressed(control))
        {
            return RowAction.None;
        }

        if (input!.Action == RowAction.Toggle && expanded == null)
        {
            Refuse("There is nothing below it to show or fold away.");
            return RowAction.None;
        }

        if (input.Action == RowAction.Button && look?.Button == null)
        {
            Refuse("It has no button.");
            return RowAction.None;
        }

        return input.Action;
    }

    public string? Menu(string id, bool open, Func<IReadOnlyList<PanelMenuItem>> items, string? search = null)
    {
        Claim(id);
        string? chosen = null;
        foreach (var item in items())
        {
            var name = $"{id}.{item.Id}";
            Claim(name);
            using (Disabled(!item.IsEnabled))
            using (item.IsPersonOnly ? PersonOnly() : null)
            {
                chosen = IsPressed(Add(new PanelControl(PanelControlKind.MenuItem, name, item.Label) { Value = item.IsChosen ? true : null })) ? item.Id : chosen;
            }
        }

        return chosen;
    }

    public void Canvas(string id, float height, Action<ICanvas> draw, string? description = null)
    {
        Claim(id);
        Add(new PanelControl(PanelControlKind.Canvas, id, LabelOf(id, null)) { Value = description });
        // Not drawn: there is nobody to look at it. Its controls beside it say the same in words.
        if (input?.Control == id && input.Drop == null)
        {
            Refuse("It is a canvas, which only a person with a mouse can use.");
        }

        Last = PanelControlKind.Canvas;
        AllowOn();
    }

    public IReadOnlyList<NodeAction> Nodes(string id, NodeGraph graph, NodeView view, NodeLive? live = null)
    {
        var actions = new List<NodeAction>();
        Canvas(id, 0, _ => { }, NodeBoard.DescriptionOf(graph));
        var drawing = _last;
        foreach (var (name, shape) in NodeShape.Of(graph))
        {
            var box = shape.Box;
            var row = $"{id}.{name}";
            var hint = $"{box.Problem?.Text} {box.Hint}".Trim();
            switch (Row(row, box.Title, 0, view.Selected.Contains(name), hint: hint.Length == 0 ? null : hint))
            {
                case RowAction.Activate:
                    actions.Add(new NodeOpened(name));
                    break;
                case RowAction.Add or RowAction.Extend:
                    view.Select([.. view.Selected, name]);
                    actions.Add(new NodeSelected());
                    break;
                case not RowAction.None:
                    view.Select(name);
                    actions.Add(new NodeSelected());
                    break;
            }

            for (var i = 0; i < shape.Inputs.Length; i++)
            {
                var (pin, json) = (shape.Inputs[i], shape.Inputs[i].Json);
                if (!shape.HasValue[i])
                {
                    continue;
                }

                using (Disabled(graph.IsLocked))
                {
                    if (this.Value($"{row}.{pin.Id}", pin.Value!, ref json, pin.Label) && json != null)
                    {
                        actions.Add(new NodeTyped(name, pin.Id, json));
                    }
                }
            }
        }

        (_last, Last) = (drawing, PanelControlKind.Canvas);
        return actions;
    }

    public void Scroll(string id, Action content, Action below, string? end = null)
    {
        ClaimScroll(id);
        content();
        below();
    }

    public void Side(string id, float width, Action main, Action side, bool first = false)
    {
        ClaimScroll(id);
        (first ? side : main)();
        (first ? main : side)();
    }

    public IDisposable Card(bool filled = false)
    {
        return new Scope(() => { });
    }

    public bool Offer(PanelDrag item, bool isQuiet = false)
    {
        CheckOffer(item);
        if (!isQuiet)
        {
            _controls[_last] = _controls[_last] with { Offers = item };
        }

        return false;
    }

    public PanelDrop? Accept(Func<PanelDrop, DropAnswer?> ask)
    {
        CheckAccept(ask);
        var control = _controls[_last] = _controls[_last] with { TakesDrops = true };
        if (input?.Drop is not { } drop || input.Control != control.Id || !IsFree(control))
        {
            return null;
        }

        var answer = ask(drop);
        if (answer is not { IsRefused: false })
        {
            Refuse(answer?.Text ?? $"It does not take \"{drop.Item.Label}\".");
            return null;
        }

        Refusal = null;
        return drop;
    }

    private bool Number<T>(PanelControlKind kind, string id, ref T value, T? min, T? max, string label, string? hint, string? unit)
        where T : struct, INumber<T>
    {
        Claim(id, min, max);
        var control = Add(new PanelControl(kind, id, label)
        {
            Value = Data<T>(value), Min = Data(min), Max = Data(max), IsWholeNumber = IsWhole<T>(), Hint = hint, Unit = unit
        });
        if (TextFor(control) is not { } text)
        {
            return false;
        }

        if (!TryRead(text, unit, value, out T wanted))
        {
            return Refuse($"\"{text}\" is not a {(control.IsWholeNumber ? "whole " : "")}number.");
        }

        return IsWithin(wanted, min, max) && Take(ref value, wanted);
    }

    private bool IsWithin<T>(T wanted, T? min, T? max) where T : struct, INumber<T>
    {
        return (!(wanted < min) && !(wanted > max)) || Refuse((min, max) switch
        {
            ({ } low, { } high) => $"{Write(wanted)} is not between {Write(low)} and {Write(high)}.",
            ({ } low, _) => $"{Write(wanted)} is below {Write(low)}, the lowest it can be.",
            _ => $"{Write(wanted)} is above {Write(max!.Value)}, the highest it can be."
        });
    }

    private PanelControl Add(PanelControl control)
    {
        _last = _controls.Count;
        _controls.Add(control = control with { IsEnabled = IsEnabled, IsPersonOnly = IsPersonOnly });
        return control;
    }

    private string? TextFor(PanelControl control)
    {
        if (!IsUsable(control))
        {
            return null;
        }

        if (input!.Value == null)
        {
            Refuse($"It is a {control.Kind}, which is not pressed but set to a value.");
        }

        return input.Value;
    }

    private bool IsPressed(PanelControl control)
    {
        if (!IsUsable(control))
        {
            return false;
        }

        if (input!.Value != null)
        {
            return Refuse($"It is a {control.Kind}, which has no value. It can be pressed.");
        }

        Refusal = null;
        return true;
    }

    // The one place that decides whether an agent may use a control.
    private bool IsUsable(PanelControl control)
    {
        if (input?.Control != control.Id)
        {
            return false;
        }

        // Accept comes after this, if the control takes anything.
        return input!.Drop == null ? IsFree(control) : Refuse("Nothing can be dropped on it.");
    }

    private bool IsFree(PanelControl control)
    {
        return control switch
        {
            { IsPersonOnly: true } => Refuse("Only the person at the screen can use it. Ask them."),
            { IsEnabled: false } => Refuse("It is disabled now."),
            _ => true
        };
    }

    private bool IsOneLine(string text)
    {
        return text.Length > LongestText ? Refuse($"The text is longer than {LongestText} characters.")
            : !text.Any(char.IsControl) || Refuse("The text must be one line, without control characters.");
    }

    // Like a person who types what is there already: that is not a change, and not an error either.
    private bool Take<T>(ref T value, T wanted) where T : IEquatable<T>
    {
        Refusal = null;
        var isNew = !wanted.Equals(value);
        value = wanted;
        return isNew;
    }

    private bool Refuse(string reason)
    {
        Refusal = $"\"{input!.Control}\" in the panel \"{_panel}\": {reason}";
        return false;
    }

    private static double? Data<T>(T? value) where T : struct, INumber<T>
    {
        return value is { } number ? Exactly(number) : null;
    }
}
