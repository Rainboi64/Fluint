//
// ImGuiPanelUi.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>Draws a panel with ImGui, into the window that is open now. Made anew for every frame.</summary>
/// <remarks>
///     Nothing of ImGui stays open between two calls: a disabled part or a row of columns is remembered here and applied to each
///     control by itself. So a panel that throws in the middle cannot leave ImGui in a state that breaks the rest of the window.
/// </remarks>
internal sealed class ImGuiPanelUi(string panel, ThemeValues theme, ILocalizationManager language) : PanelRules(panel, language), IPanelUi
{
    // The label stands left of its field and takes this part of the line.
    private const float LabelPart = 0.4f;
    private const float LongestLabel = 140;

    private readonly string _panel = panel;
    private float _cell;
    private int _column;
    private float _left;

    private float Gap => theme[ThemeSize.ItemSpacing].X;

    public void Begin()
    {
        ImGui.PushID(_panel);
    }

    public void End()
    {
        ImGui.PopID();
    }

    public override IDisposable Columns(int count)
    {
        var scope = base.Columns(count);
        _column = 0;
        _left = ImGui.GetCursorPosX();
        _cell = MathF.Max(MathF.Floor((ImGui.GetContentRegionAvail().X - Gap * (count - 1)) / count), 1);
        return scope;
    }

    public void Heading(string text)
    {
        Place();
        var size = ImGui.GetFontSize() * 0.85f;
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, theme[ThemeSize.ItemSpacing].Y / 2);
        ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), size, at, Color(ThemeColor.Muted), text);
        ImGui.Dummy(new Vector2(1, size + theme[ThemeSize.ItemSpacing].Y / 2));
    }

    public void Text(string text, ThemeColor color = ThemeColor.Text)
    {
        var width = Place();
        ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.ColorOf(theme, color));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    public bool Button(string id, string label, bool primary = false, string? hint = null)
    {
        Claim(id);
        var width = Place();
        if (primary)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ImGuiTheme.ColorOf(theme, ThemeColor.Accent));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGuiTheme.ColorOf(theme, ThemeColor.AccentHover));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ImGuiTheme.ColorOf(theme, ThemeColor.AccentPressed));
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.ColorOf(theme, ThemeColor.Backdrop));
        }

        ImGui.BeginDisabled(!IsEnabled);
        var isPressed = ImGui.Button(Named(label, id), new Vector2(width, 0));
        ImGui.EndDisabled();
        if (primary)
        {
            ImGui.PopStyleColor(4);
        }

        Hint(hint);
        return isPressed;
    }

    public bool Checkbox(string id, ref bool value, string? label = null, string? hint = null)
    {
        Field(id, label);
        ImGui.BeginDisabled(!IsEnabled);
        var isChanged = ImGui.Checkbox(Named("", id), ref value);
        ImGui.EndDisabled();
        Hint(hint);
        return isChanged;
    }

    public bool Number<T>(string id, ref T value, T? min = null, T? max = null, string? label = null, string? hint = null)
        where T : struct, INumber<T>
    {
        Claim(id, min, max);
        Label(id, label);
        var shown = value.ToString(IsWhole<T>() ? null : "0.####", CultureInfo.InvariantCulture);
        var text = shown is "-0" ? "0" : shown;
        var isDone = Input(id, ref text, "", false);
        Hint(hint);
        if (!isDone || !TryRead<T>(text, out var entered))
        {
            return false;
        }

        entered = min is { } low && entered < low ? low : entered;
        entered = max is { } high && entered > high ? high : entered;
        return Take(ref value, entered);
    }

    public bool Slider<T>(string id, ref T value, T min, T max, string? label = null, string? hint = null) where T : struct, INumber<T>
    {
        Claim<T>(id, min, max);
        Label(id, label);
        ImGui.BeginDisabled(!IsEnabled);
        bool isChanged;
        T moved;
        // Always clamp: a number can also be typed into a slider, with Ctrl and a click.
        if (IsWhole<T>())
        {
            var number = Fit(int.CreateSaturating(value));
            isChanged = ImGui.SliderInt(Named("", id), ref number, Fit(int.CreateSaturating(min)), Fit(int.CreateSaturating(max)), "%d",
                ImGuiSliderFlags.AlwaysClamp);
            moved = isChanged ? T.CreateSaturating(number) : value;
        }
        else
        {
            var number = Fit(float.CreateSaturating(value));
            var (low, high) = (Fit(float.CreateSaturating(min)), Fit(float.CreateSaturating(max)));
            var range = high - low;
            // About a thousand steps, whatever the range is.
            var decimals = range > 0 ? Math.Clamp(3 - (int)MathF.Ceiling(MathF.Log10(range)), 0, 6) : 0;
            isChanged = ImGui.SliderFloat(Named("", id), ref number, low, high, $"%.{decimals}f", ImGuiSliderFlags.AlwaysClamp);
            // Clamped again, because the limit as a float can be a little past the limit itself.
            moved = isChanged ? T.Clamp(T.CreateSaturating(number), min, max) : value;
        }

        ImGui.EndDisabled();
        Hint(hint);
        return isChanged && Take(ref value, moved);
    }

    public bool TextField(string id, ref string value, string? label = null, string? placeholder = null, bool whileTyping = false,
        string? hint = null)
    {
        Claim(id);
        Label(id, label);
        var text = value;
        var isDone = Input(id, ref text, placeholder ?? "", whileTyping);
        Hint(hint);
        return isDone && Take(ref value, text);
    }

    public bool Choice(string id, ref string value, IReadOnlyList<string> choices, string? label = null, bool allowOther = false,
        string? placeholder = null, string? hint = null)
    {
        Claim(id);
        Label(id, label);
        var chosen = value;
        if (!allowOther)
        {
            ImGui.BeginDisabled(!IsEnabled);
            var isOpen = ImGui.BeginCombo(Named("", id), Shown(value, placeholder));
            if (isOpen)
            {
                chosen = Pick(choices, value, placeholder);
                ImGui.EndCombo();
            }

            ImGui.EndDisabled();
            if (!isOpen)
            {
                Hint(hint);
            }

            return Take(ref value, chosen);
        }

        var button = ImGui.GetFrameHeight();
        var gap = theme[ThemeSize.ItemInnerSpacing].X;
        ImGui.SetNextItemWidth(MathF.Max(ImGui.CalcItemWidth() - button - gap, 1));
        var isDone = Input(id, ref chosen, placeholder ?? "", false);
        Hint(hint);
        ImGui.SameLine(0, gap);
        ImGui.BeginDisabled(!IsEnabled || choices.Count == 0);
        if (ImGui.ArrowButton($"{id}/list", ImGuiDir.Down))
        {
            ImGui.OpenPopup($"{id}/choices");
        }

        ImGui.EndDisabled();
        if (ImGui.BeginPopup($"{id}/choices"))
        {
            var picked = Pick(choices, value, placeholder);
            ImGui.EndPopup();
            // Disabled while the list was open: it is still there, and does nothing.
            if (IsEnabled && picked != value)
            {
                (chosen, isDone) = (picked, true);
            }
        }

        return isDone && Take(ref value, chosen);
    }

    public RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null)
    {
        Claim(id);
        var size = new Vector2(Place(), ImGui.GetFrameHeight());
        if (!ImGui.IsRectVisible(size))
        {
            ImGui.Dummy(size);
            return RowAction.None;
        }

        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!IsEnabled);
        var isClicked = ImGui.InvisibleButton(Named("", id), size);
        ImGui.EndDisabled();
        var isHovered = ImGui.IsItemHovered();
        Hint(hint);

        var list = ImGui.GetWindowDrawList();
        if (selected || isHovered)
        {
            list.AddRectFilled(at, at + size, selected ? Color(ThemeColor.Accent, isHovered ? 0.24f : 0.18f) : Color(ThemeColor.Hover),
                theme[ThemeSize.FrameRounding].X);
        }

        var arrow = ImGui.GetFontSize();
        var x = at.X + theme[ThemeSize.ItemInnerSpacing].X + depth * theme[ThemeSize.IndentSpacing].X;
        var opacity = IsEnabled ? 1 : 0.5f;
        if (expanded is { } isOpen)
        {
            var (center, half) = (new Vector2(x + arrow / 2, at.Y + size.Y / 2), arrow / 4);
            if (isOpen)
            {
                list.AddTriangleFilled(center + new Vector2(-half, -half / 2), center + new Vector2(half, -half / 2), center + new Vector2(0, half),
                    Color(ThemeColor.Muted, opacity));
            }
            else
            {
                list.AddTriangleFilled(center + new Vector2(-half / 2, -half), center + new Vector2(half, 0), center + new Vector2(-half / 2, half),
                    Color(ThemeColor.Muted, opacity));
            }
        }

        list.PushClipRect(at, at + size, true);
        list.AddText(new Vector2(x + arrow + theme[ThemeSize.ItemInnerSpacing].X, at.Y + (size.Y - ImGui.GetTextLineHeight()) / 2),
            Color(selected ? ThemeColor.Accent : ThemeColor.Text, opacity), label);
        list.PopClipRect();

        if (IsEnabled && isHovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            return expanded != null && ImGui.GetMousePos().X < x + arrow ? RowAction.None : RowAction.Activate;
        }

        if (!isClicked)
        {
            return RowAction.None;
        }

        var io = ImGui.GetIO();
        return expanded != null && ImGui.GetMousePos().X < x + arrow ? RowAction.Toggle
            : io.KeyShift ? RowAction.Extend
            : io.KeyCtrl || io.KeySuper ? RowAction.Add
            : RowAction.Select;
    }

    public void Canvas(string id, float height, Action<ICanvas> draw, string? description = null)
    {
        Claim(id);
        var size = new Vector2(Place(), MathF.Max(height, 1));
        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!IsEnabled);
        ImGui.InvisibleButton(Named("", id), size);
        ImGui.EndDisabled();
        var isHeld = IsEnabled && ImGui.IsItemActive();
        var pointer = isHeld || (IsEnabled && ImGui.IsItemHovered()) ? ImGui.GetMousePos() - at : (Vector2?)null;
        var list = ImGui.GetWindowDrawList();
        list.PushClipRect(at, at + size, true);
        try
        {
            draw(new ImGuiCanvas(list, theme, at, size, pointer, isHeld));
        }
        finally
        {
            list.PopClipRect();
        }
    }

    // Goes to where the next thing belongs, and says how wide it is.
    private float Place()
    {
        if (ColumnCount == 0)
        {
            return MathF.Max(ImGui.GetContentRegionAvail().X, 1);
        }

        var column = _column++ % ColumnCount;
        if (column > 0)
        {
            ImGui.SameLine(_left + column * (_cell + Gap));
        }

        return _cell;
    }

    private void Field(string id, string? label)
    {
        Claim(id);
        Label(id, label);
    }

    // The label, and then the place and width of the field.
    private void Label(string id, string? label)
    {
        var width = Place();
        var left = ImGui.GetCursorPosX();
        var text = LabelOf(id, label);
        if (text.Length > 0)
        {
            // Under each other the fields line up; side by side there is no room to give away.
            var part = MathF.Min(width * LabelPart, LongestLabel);
            part = ColumnCount > 0 ? MathF.Min(part, ImGui.CalcTextSize(text).X + Gap) : part;
            var at = ImGui.GetCursorScreenPos();
            ImGui.AlignTextToFramePadding();
            ImGui.PushClipRect(at, at + new Vector2(MathF.Max(part - Gap / 2, 1), ImGui.GetFrameHeight()), true);
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.ColorOf(theme, ThemeColor.Muted));
            ImGui.TextUnformatted(text);
            ImGui.PopStyleColor();
            ImGui.PopClipRect();
            ImGui.SameLine(left + part);
            width -= part;
        }

        ImGui.SetNextItemWidth(MathF.Max(width, 1));
    }

    // True when the person is done, or after every letter when that is wanted.
    private bool Input(string id, ref string text, string placeholder, bool whileTyping)
    {
        // ImGui counts bytes and cuts off what does not fit, so a longer text that is there already gets its room.
        var room = (uint)Math.Max(LongestText * 4, Encoding.UTF8.GetByteCount(text) + 1);
        var before = text;
        ImGui.BeginDisabled(!IsEnabled);
        var isChanged = ImGui.InputTextWithHint(Named("", id), placeholder, ref text, room);
        ImGui.EndDisabled();
        if (!(whileTyping ? isChanged : ImGui.IsItemDeactivatedAfterEdit()) || text == before)
        {
            return false;
        }

        text = text.Length > LongestText ? text[..LongestText] : text;
        return true;
    }

    private static string Pick(IReadOnlyList<string> choices, string value, string? placeholder)
    {
        var picked = value;
        for (var i = 0; i < choices.Count; i++)
        {
            if (ImGui.Selectable(Named(Shown(choices[i], placeholder), i.ToString(CultureInfo.InvariantCulture)), choices[i] == value))
            {
                picked = choices[i];
            }
        }

        return picked;
    }

    // ImGui ends the program with an assertion when a slider goes further than half of what its type can hold.
    private static T Fit<T>(T limit) where T : INumber<T>, IMinMaxValue<T>
    {
        var two = T.One + T.One;
        return T.Clamp(limit, T.MinValue / two, T.MaxValue / two);
    }

    private static string Shown(string word, string? placeholder)
    {
        return word.Length == 0 ? placeholder ?? "" : word;
    }

    // ImGui knows a control by its text, and forgets that it is held down when the text changes. After ### it takes only the id.
    private static string Named(string label, string id)
    {
        return $"{label.Replace("##", "# #")}###{id}";
    }

    private static void Hint(string? text)
    {
        if (text != null && ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal | ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 22);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    private static bool Take<T>(ref T value, T entered) where T : IEquatable<T>
    {
        var isNew = !entered.Equals(value);
        value = entered;
        return isNew;
    }

    private uint Color(ThemeColor role, float opacity = 1)
    {
        return ImGui.ColorConvertFloat4ToU32(ImGuiTheme.ColorOf(theme, role, opacity));
    }
}
