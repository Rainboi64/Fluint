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
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>What an agent wants to do to one control: give it a value, or press it when <paramref name="Value" /> is null.</summary>
internal sealed record PanelInput(string Control, string? Value, RowAction Action = RowAction.Select);

/// <summary>
///     Draws a panel into a list instead of onto the screen. It uses no ImGui, so it works for a panel that is not visible and
///     cannot disturb one that is.
/// </summary>
/// <remarks>
///     An input is given to its control in the middle of this, exactly where a person's input would arrive. The rules are
///     checked at that moment, against the control as it is then and not as the agent has seen it earlier.
/// </remarks>
internal sealed class PanelReader(string panel, ILocalizationManager language, PanelInput? input = null) : PanelRules(panel, language), IPanelUi
{
    private readonly List<PanelControl> _controls = [];
    private readonly string _panel = panel;

    public IReadOnlyList<PanelControl> Controls => _controls;

    /// <summary>Why the input was not used. Null when it was.</summary>
    public string? Refusal
    {
        get;
        private set;
    } = input == null ? null : $"There is no control \"{input.Control}\" in the panel \"{panel}\" now. Read the panel again.";

    public void Heading(string text)
    {
        _controls.Add(new PanelControl(PanelControlKind.Heading, null, text));
    }

    public void Text(string text, ThemeColor color = ThemeColor.Text)
    {
        _controls.Add(new PanelControl(PanelControlKind.Text, null, text));
    }

    public bool Button(string id, string label, bool primary = false, string? hint = null)
    {
        Claim(id);
        return IsPressed(Add(new PanelControl(PanelControlKind.Button, id, label) { Hint = hint }));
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

    public bool Number<T>(string id, ref T value, T? min = null, T? max = null, string? label = null, string? hint = null)
        where T : struct, INumber<T>
    {
        return Number(PanelControlKind.Number, id, ref value, min, max, label, hint);
    }

    public bool Slider<T>(string id, ref T value, T min, T max, string? label = null, string? hint = null) where T : struct, INumber<T>
    {
        return Number(PanelControlKind.Slider, id, ref value, min, max, label, hint);
    }

    public bool TextField(string id, ref string value, string? label = null, string? placeholder = null, bool whileTyping = false,
        string? hint = null)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.TextField, id, LabelOf(id, label)) { Value = value, Hint = hint ?? placeholder });
        return TextFor(control) is { } text && IsOneLine(text) && Take(ref value, text);
    }

    public bool Choice(string id, ref string value, IReadOnlyList<string> choices, string? label = null, bool allowOther = false,
        string? placeholder = null, string? hint = null)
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

    public RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null)
    {
        Claim(id);
        var control = Add(new PanelControl(PanelControlKind.Row, id, label)
        {
            Depth = depth, IsSelected = selected, IsExpanded = expanded, Hint = hint
        });
        if (!IsPressed(control))
        {
            return RowAction.None;
        }

        if (input!.Action == RowAction.Toggle && expanded == null)
        {
            Refuse("There is nothing below it to show or fold away.");
            return RowAction.None;
        }

        return input.Action;
    }

    public void Canvas(string id, float height, Action<ICanvas> draw, string? description = null)
    {
        Claim(id);
        Add(new PanelControl(PanelControlKind.Canvas, id, LabelOf(id, null)) { Value = description });
        // Not drawn: there is nobody to look at it. Its controls beside it say the same in words.
        if (input?.Control == id)
        {
            Refuse("It is a canvas, which only a person with a mouse can use.");
        }
    }

    private bool Number<T>(PanelControlKind kind, string id, ref T value, T? min, T? max, string? label, string? hint) where T : struct, INumber<T>
    {
        Claim(id, min, max);
        var control = Add(new PanelControl(kind, id, LabelOf(id, label))
        {
            Value = Data<T>(value), Min = Data(min), Max = Data(max), IsWholeNumber = IsWhole<T>(), Hint = hint
        });
        if (TextFor(control) is not { } text)
        {
            return false;
        }

        if (!TryRead<T>(text, out var wanted))
        {
            return Refuse($"\"{text}\" is not a {(control.IsWholeNumber ? "whole " : "")}number.");
        }

        if (wanted < min || wanted > max)
        {
            return Refuse((min, max) switch
            {
                ({ } low, { } high) => $"{Write(wanted)} is not between {Write(low)} and {Write(high)}.",
                ({ } low, _) => $"{Write(wanted)} is below {Write(low)}, the lowest it can be.",
                _ => $"{Write(wanted)} is above {Write(max!.Value)}, the highest it can be."
            });
        }

        return Take(ref value, wanted);
    }

    private PanelControl Add(PanelControl control)
    {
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
        // Through text, because 0.1f as a double is 0.10000000149.
        return value is { } number ? double.Parse(Write(number), CultureInfo.InvariantCulture) : null;
    }
}
