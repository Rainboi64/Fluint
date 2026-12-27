//
// ImGuiPanelUi.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using Fluint.Layer.Input;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels.Nodes;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>Draws a panel with ImGui, into the window that is open now. Made anew for every frame.</summary>
/// <remarks>
///     Nothing of ImGui stays open between two calls: a disabled part or a row of columns is remembered here and applied to each
///     control by itself. So a panel that throws in the middle cannot leave ImGui in a state that breaks the rest of the window.
/// </remarks>
/// <param name="panel">The id of the panel.</param>
/// <param name="theme">The colours and sizes of this frame.</param>
/// <param name="language">For labels that are not given.</param>
/// <param name="memory">What this panel has to know from one frame to the next.</param>
/// <param name="hand">What the person is dragging from one control to another.</param>
/// <param name="layout">Where its state and note are kept.</param>
/// <param name="isUpsideDown">Whether the graphics card keeps the first row of a picture at the bottom.</param>
/// <param name="fingers">What happens on the touchpad in this frame.</param>
internal sealed class ImGuiPanelUi(string panel, ThemeValues theme, ILocalizationManager language, PanelMemory memory, PanelHand hand,
    Func<IPanelLayout?> layout, Func<bool> isUpsideDown, GestureSnapshot fingers = default)
    : PanelRules(panel, language, layout), IPanelUi
{
    // The label stands left of its field and takes this part of the line, or more when one of them is longer.
    private const float LabelPart = 0.4f;
    private const float LongestLabel = 140;

    // A field is never narrower than this because of its label. A label that needs more room stands above.
    private const float LeastField = 96;

    // In a line of buttons, a field for a word or two needs no more than this.
    private const float WidestField = 240;

    // A whole number changes by one step for this many points of a drag; one per point would be too fast.
    private const float PointsPerWhole = 8;

    private readonly string _panel = panel;
    private (float Left, float Width)[] _cells = [];
    private int _column;
    private bool _isLineEmpty;

    // What is kept free at the right, for the cards that are open.
    private float _inset;

    // Where the control that was shown last is, if it can be seen, and whether the mouse holds it.
    private (Vector2 From, Vector2 To, bool IsHeld)? _last;

    // The last canvas, and the place on it for the control that comes next.
    private (string Id, Vector2 At, Vector2 Size) _canvas;
    private (Vector2 At, float Width)? _on;

    // How large each tile of the list is that is being shown, or null outside of one with tiles.
    private Vector2? _tile;

    public bool IsContinuing
    {
        get;
        private set;
    }

    public bool HasKeyboard
    {
        get;
        private set;
    }

    /// <summary>When the window becomes as wide as what is in it: how wide that can be before a line has to break. Null when it has its own width.</summary>
    public float? Widest
    {
        get;
        set;
    }

    /// <summary>Whether its canvases are over everything else on the screen, see <see cref="OverlayPlace.IsGlass" />.</summary>
    public bool IsOver
    {
        get;
        set;
    }

    private float Gap => theme[ThemeSize.ItemSpacing].X;

    public void Begin()
    {
        ImGui.PushID(_panel);
        (memory.LabelWidth, memory.WidestLabel) = (memory.WidestLabel, 0);
    }

    public void End()
    {
        ImGui.PopID();
    }

    public override IDisposable Columns(params ReadOnlySpan<float> parts)
    {
        var scope = base.Columns(parts);
        _column = 0;
        _cells = new (float, float)[parts.Length];
        var left = ImGui.GetCursorPosX();
        var (space, sum) = (MathF.Max(ImGui.GetContentRegionAvail().X - _inset - Gap * (parts.Length - 1), 1), 0f);
        foreach (var part in parts)
        {
            sum += part;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            var width = MathF.Max(MathF.Floor(space * parts[i] / sum), 1);
            _cells[i] = (left, width);
            left += width + Gap;
        }

        return scope;
    }

    public override IDisposable Line()
    {
        _isLineEmpty = true;
        return base.Line();
    }

    public void Heading(string text, bool main = false, string? note = null)
    {
        var width = Place();
        var size = ImGui.GetFontSize() * (main ? 1 : 0.8f);
        if (!main && ColumnCount == 0 && !IsLine)
        {
            // Above each group a line from one side of the panel to the other.
            var (line, inside) = (ImGui.GetCursorScreenPos() + new Vector2(0, theme[ThemeSize.ItemSpacing].Y / 2), theme[ThemeSize.WindowPadding].X);
            var paper = ImGui.GetWindowDrawList();
            // Over the empty edge of the panel too, but not over what is above or below it.
            var left = ImGui.GetWindowPos().X;
            paper.PushClipRect(new Vector2(left, paper.GetClipRectMin().Y), new Vector2(left + ImGui.GetWindowWidth(), paper.GetClipRectMax().Y));
            paper.AddRectFilled(line - new Vector2(inside, 0), line + new Vector2(width + inside, 1), Color(ThemeColor.Border));
            paper.PopClipRect();
            ImGui.Dummy(new Vector2(1, theme[ThemeSize.ItemSpacing].Y));
        }

        var at = ImGui.GetCursorScreenPos() + new Vector2(0, main ? 0 : theme[ThemeSize.ItemSpacing].Y / 2);
        var list = ImGui.GetWindowDrawList();
        list.PushClipRect(at, at + new Vector2(width, size * 1.4f), true);
        list.AddText(ImGui.GetFont(), size, at, Color(main ? ThemeColor.Text : ThemeColor.Muted), text);
        if (note != null)
        {
            var (small, after) = (ImGui.GetFontSize() * 0.8f, ImGui.CalcTextSize(text).X * size / ImGui.GetFontSize() + theme[ThemeSize.ItemSpacing].X);
            // On the line that the letters stand on, not in the middle.
            list.AddText(ImGui.GetFont(), small, at + new Vector2(after, MathF.Round((size - small) * 0.8f)), Color(ThemeColor.Muted), note);
        }

        list.PopClipRect();
        ImGui.Dummy(new Vector2(1, size + (main ? 2 : theme[ThemeSize.ItemSpacing].Y / 2)));
    }

    public void Title(string text)
    {
        var size = MathF.Round(ImGui.GetFontSize() * 1.6f);
        Place();
        ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), size, ImGui.GetCursorScreenPos(), Color(ThemeColor.Text), text);
        ImGui.Dummy(new Vector2(1, MathF.Round(size * 1.5f)));
    }

    public void Text(string text, ThemeColor color = ThemeColor.Text)
    {
        var width = Place(IsLine ? ImGui.CalcTextSize(text).X + 1 : null);
        if (IsLine)
        {
            ImGui.AlignTextToFramePadding();
        }

        ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.ColorOf(theme, color));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    public bool Button(string id, string label, bool primary = false, string? hint = null, PanelIcon? icon = null)
    {
        Claim(id);
        var width = Place(!IsLine ? null : icon != null ? ImGui.GetFrameHeight() : ImGui.CalcTextSize(label).X + theme[ThemeSize.FramePadding].X * 2);
        if (primary)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ImGuiTheme.ColorOf(theme, ThemeColor.AccentFill));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGuiTheme.ColorOf(theme, ThemeColor.AccentPressed));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ImGuiTheme.ColorOf(theme, ThemeColor.AccentFill));
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.ColorOf(theme, theme.TextOn(ThemeColor.AccentFill)));
        }

        ImGui.BeginDisabled(!IsEnabled);
        var (at, size) = (ImGui.GetCursorScreenPos(), new Vector2(icon != null && ColumnCount == 0 ? ImGui.GetFrameHeight() : width, 0));
        var isPressed = ImGui.Button(Named(icon == null ? label : "", id), size) && !hand.IsBusy;
        ImGui.EndDisabled();
        Remember(PanelControlKind.Button, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        if (icon != null)
        {
            var center = at + new Vector2(size.X, ImGui.GetFrameHeight()) / 2;
            var color = Color(primary ? theme.TextOn(ThemeColor.AccentFill) : ImGui.IsItemHovered() ? ThemeColor.Text : ThemeColor.Muted, Opacity);
            PanelDrawing.Icon(ImGui.GetWindowDrawList(), icon, center, color, ImGui.GetFontSize() * 0.75f);
        }

        if (primary)
        {
            ImGui.PopStyleColor(4);
        }

        Hint(icon == null ? hint : hint ?? label);
        return isPressed;
    }

    public bool Checkbox(string id, ref bool value, string? label = null, string? hint = null)
    {
        Claim(id);
        var isBeside = ColumnCount > 0;
        var width = isBeside ? Place() : 0;
        var text = LabelOf(id, label);
        if (!isBeside)
        {
            Label(text);
        }

        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!IsEnabled);
        if (isBeside)
        {
            ImGui.PushClipRect(at, at + new Vector2(width, ImGui.GetFrameHeight()), true);
        }

        // Side by side there is no line of fields to keep to, so the words stand behind, where a click on them counts too.
        var isChanged = ImGui.Checkbox(Named(isBeside ? text : "", id), ref value);
        if (isBeside)
        {
            ImGui.PopClipRect();
        }

        ImGui.EndDisabled();
        Hint(hint);
        return isChanged;
    }

    public bool Number<T>(string id, ref T value, T? min = null, T? max = null, string? label = null, string? hint = null, T? step = null,
        string? unit = null) where T : struct, INumber<T>
    {
        Claim(id, min, max);
        var isDragged = Label(LabelOf(id, label), step == null ? null : id) && Drag(id, ref value, min, max, step!.Value);
        var isEntered = Entry(id, ref value, min, max, unit, 4);
        Hint(hint);
        return isDragged || isEntered;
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
        if (ColumnCount > 0 || numbers.Count == 0)
        {
            throw new PanelException(numbers.Count == 0 ? $"There are no numbers in the control \"{id}\"." : $"The control \"{id}\" has columns of its own, so it cannot be in one.");
        }

        if (LabelOf(id, label) is { Length: > 0 } text)
        {
            Heading(text);
        }

        (int, NumberChange)? used = null;
        var wasContinuing = false;
        var letters = ImGui.GetFontSize() * 0.75f;
        using (Columns(numbers.Count))
        {
            for (var i = 0; i < numbers.Count; i++)
            {
                var number = numbers[i];
                Claim(number.Id, number.Min, number.Max);
                var (width, height) = (Place(), ImGui.GetFrameHeight());
                var (at, size) = (ImGui.GetCursorScreenPos(), new Vector2(width, height));
                var letter = 10 + ImGui.CalcTextSize(number.Letter).X * 0.75f;
                var isPointed = IsEnabled && hand.Item == null && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, at + size);
                var list = ImGui.GetWindowDrawList();
                list.AddRectFilled(at, at + size, Color(isPointed ? ThemeColor.Hover : ThemeColor.Field, Opacity), theme[ThemeSize.FrameRounding].X);
                var value = number.Value ?? 0;
                NumberChange? change = Handle(number.Id, new Vector2(letter, height)) && number.Value != null
                                       && Drag(number.Id, ref value, number.Min, number.Max, number.Step) ? NumberChange.To(value) : null;
                list.AddText(ImGui.GetFont(), letters, at + new Vector2(7, MathF.Round((height - letters) / 2)), Color(number.Color, Opacity), number.Letter);
                ImGui.SameLine(0, 0);
                if (Typed(number.Id, number.Value is { } shown ? Shown(shown, 3) + (number.Unit == "°" ? "°" : "") : "", number.Unit, MathF.Max(width - letter, 1), 1, out var typed))
                {
                    change = typed;
                }

                Frame(number.Id, number.Unit, at, at + size);
                Hint(number.Hint == null ? number.Label : $"{number.Label}. {number.Hint}");
                if (change is not { } wanted)
                {
                    continue;
                }

                // Of several things each has a limit of its own, and that is for whoever knows them.
                if (number.Value is { } before)
                {
                    var after = wanted.Of(before);
                    after = number.Min is { } low && after < low ? low : number.Max is { } high && after > high ? high : after;
                    if (after.Equals(before))
                    {
                        continue;
                    }

                    wanted = after.Equals(wanted.Of(before)) ? wanted : NumberChange.To(after);
                }

                (used, wasContinuing) = ((i, wanted), IsContinuing);
            }
        }

        IsContinuing = wasContinuing;
        return used;
    }

    public bool Slider<T>(string id, ref T value, T min, T max, string? label = null, string? hint = null) where T : struct, INumber<T>
    {
        Claim<T>(id, min, max);
        Label(LabelOf(id, label));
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
        if (ImGui.IsItemActivated())
        {
            memory.BeginDrag(id, 0);
        }

        Hint(hint);
        if (!isChanged || !Take(ref value, moved))
        {
            return false;
        }

        IsContinuing = memory.Report(id);
        return true;
    }

    public bool TextField(string id, ref string value, string? label = null, string? placeholder = null, bool whileTyping = false,
        string? hint = null, bool focus = false)
    {
        Claim(id);
        Label(LabelOf(id, label));
        if (focus && IsEnabled)
        {
            ImGui.SetKeyboardFocusHere();
        }

        var text = value;
        var isDone = Input(id, ref text, placeholder ?? "", whileTyping);
        Hint(hint);
        return isDone && Take(ref value, text);
    }

    public bool Compose(string id, ref string text, string? placeholder = null)
    {
        Claim(id);
        var width = Place();
        if (memory.Refocus == id)
        {
            memory.Refocus = null;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(width);
        var isSent = Entry(id, ref text, placeholder, ImGuiInputTextFlags.None);
        memory.Refocus = isSent ? id : memory.Refocus;
        return isSent;
    }

    public SearchKey Search(string id, ref string text, string? placeholder = null, bool focus = false, bool small = false)
    {
        Claim(id);
        var (width, height) = (Place(), small ? ImGui.GetFrameHeight() : MathF.Round(ImGui.GetFontSize() * 2.6f));
        var at = ImGui.GetCursorScreenPos();
        var side = MathF.Round(height * 0.95f);
        if (small)
        {
            ImGui.GetWindowDrawList().AddRectFilled(at, at + new Vector2(width, height), Color(ThemeColor.Field, Opacity), theme[ThemeSize.FrameRounding].X);
        }

        PanelDrawing.Icon(ImGui.GetWindowDrawList(), Magnifier, at + new Vector2(side / 2, height / 2), Color(ThemeColor.Muted), ImGui.GetFontSize() * (small ? 0.75f : 1));
        var had = memory.Typing == id;
        if ((focus || memory.Refocus == id) && IsEnabled)
        {
            memory.Refocus = null;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetCursorScreenPos(at + new Vector2(side, 0));
        ImGui.SetNextItemWidth(MathF.Max(width - side, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(0, (height - ImGui.GetFontSize()) / 2));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, 0);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, 0);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, 0);
        var (before, wasEmpty) = (text, text.Length == 0);
        var room = (uint)Math.Max(LongestText * 4, Encoding.UTF8.GetByteCount(text) + 1);
        ImGui.BeginDisabled(!IsEnabled);
        // A large one is what one looks for something with and leaves again. A small one stays, and gets the keyboard back like every field.
        var (flags, end) = small ? Returning(id) : default;
        ImGui.InputTextWithHint(Named("", id), placeholder ?? "", ref text, room, flags, end);
        ImGui.EndDisabled();
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar(2);
        text = text.Length > LongestText ? text[..LongestText] : text;
        HasKeyboard = ImGui.IsItemActive();
        if (small)
        {
            Typing(id);
        }

        if (small && HasKeyboard)
        {
            Outline(at, at + new Vector2(width, height), ThemeColor.Accent);
        }

        memory.Typing = HasKeyboard ? id : memory.Typing == id ? null : memory.Typing;

        // Enter ends the typing for ImGui, but here the person goes on with what comes next.
        var isEntered = had && (ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false));
        memory.Refocus = isEntered ? id : memory.Refocus;
        var io = ImGui.GetIO();
        return !IsEnabled ? SearchKey.None
            : isEntered ? io.KeyCtrl || io.KeySuper ? SearchKey.CommandEnter : io.KeyShift ? SearchKey.ShiftEnter : SearchKey.Enter
            : text != before ? SearchKey.Typed
            : !had ? SearchKey.None
            : ImGui.IsKeyPressed(ImGuiKey.UpArrow) ? SearchKey.Up
            : ImGui.IsKeyPressed(ImGuiKey.DownArrow) ? SearchKey.Down
            : wasEmpty && ImGui.IsKeyPressed(ImGuiKey.Backspace, false) ? SearchKey.Back
            : SearchKey.None;
    }

    public bool Link(string id, string text, ThemeColor color = ThemeColor.Accent, string? hint = null)
    {
        Claim(id);
        var width = Place(IsLine ? ImGui.CalcTextSize(text).X + 1 : null);
        var (at, size) = (ImGui.GetCursorScreenPos(), new Vector2(width, ImGui.GetFrameHeight()));
        ImGui.BeginDisabled(!IsEnabled);
        var isPressed = ImGui.InvisibleButton(Named("", id), size) && !hand.IsBusy;
        ImGui.EndDisabled();
        Remember(PanelControlKind.Button, at, at + size);
        var isHovered = IsEnabled && ImGui.IsItemHovered();
        if (isHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var list = ImGui.GetWindowDrawList();
        list.PushClipRect(at, at + size, true);
        var shown = isHovered && color == ThemeColor.Accent ? ThemeColor.AccentHover : color;
        list.AddText(at + new Vector2(0, theme[ThemeSize.FramePadding].Y), Color(shown, Opacity), text);
        list.PopClipRect();
        Hint(hint);
        return isPressed;
    }

    public bool Secret(string id, out string value, string? label = null, string? placeholder = null)
    {
        Claim(id);
        Label(LabelOf(id, label));

        // Empty on every frame: ImGui keeps what is typed while the field has the keyboard, and nobody keeps it after that.
        value = "";
        if (Entry(id, ref value, placeholder, ImGuiInputTextFlags.Password))
        {
            return value.Length > 0;
        }

        value = "";
        return false;
    }

    public bool Choice(string id, ref string value, IReadOnlyList<string> choices, string? label = null, bool allowOther = false,
        string? placeholder = null, string? hint = null, bool open = false)
    {
        Claim(id);
        if (open && !allowOther)
        {
            return Beside(id, ref value, choices, hint);
        }

        Label(LabelOf(id, label));
        var chosen = value;
        if (!allowOther)
        {
            ImGui.BeginDisabled(!IsEnabled);
            var right = ImGui.GetCursorScreenPos() + new Vector2(ImGui.CalcItemWidth() - ImGui.GetFrameHeight() / 2, ImGui.GetFrameHeight() / 2);
            var isOpen = ImGui.BeginCombo(Named("", id), Shown(value, placeholder), ImGuiComboFlags.NoArrowButton);
            if (isOpen)
            {
                chosen = Pick(choices, value, placeholder);
                ImGui.EndCombo();
            }

            ImGui.EndDisabled();
            if (!isOpen)
            {
                PanelDrawing.Chevron(ImGui.GetWindowDrawList(), right, ImGui.GetFontSize() * 0.24f, true, Color(ThemeColor.Muted, Opacity));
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
        ImGui.PushStyleColor(ImGuiCol.Button, ImGuiTheme.ColorOf(theme, ThemeColor.Field));
        if (ImGui.Button(Named("", $"{id}/list"), new Vector2(button, button)))
        {
            ImGui.OpenPopup($"{id}/choices");
        }

        ImGui.PopStyleColor();
        PanelDrawing.Chevron(ImGui.GetWindowDrawList(), (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2, ImGui.GetFontSize() * 0.24f, true,
            Color(ThemeColor.Muted, choices.Count == 0 ? 0.4f : Opacity));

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

    // Words beside each other, of which one has a plate.
    private bool Beside(string id, ref string value, IReadOnlyList<string> choices, string? hint)
    {
        var (padding, height) = (theme[ThemeSize.FramePadding].X, ImGui.GetFrameHeight());
        var widths = choices.Select(choice => MathF.Round(ImGui.CalcTextSize(choice).X + padding * 2)).ToList();
        Place(widths.Sum());
        var (from, chosen) = (ImGui.GetCursorScreenPos(), value);
        var at = from;
        var list = ImGui.GetWindowDrawList();
        ImGui.BeginDisabled(!IsEnabled);
        for (var i = 0; i < choices.Count; i++)
        {
            ImGui.SetCursorScreenPos(at);
            var size = new Vector2(MathF.Max(widths[i], 1), height);
            if (ImGui.InvisibleButton(Named("", $"{id}/{i}"), size) && !hand.IsBusy)
            {
                chosen = choices[i];
            }

            var (isChosen, isHovered) = (choices[i] == value, ImGui.IsItemHovered());
            if (isChosen || isHovered)
            {
                list.AddRectFilled(at + new Vector2(0, 1), at + size - new Vector2(0, 1), isChosen ? Color(ThemeColor.Accent, 0.18f) : Color(ThemeColor.Hover),
                    theme[ThemeSize.FrameRounding].X);
            }

            list.AddText(at + new Vector2(padding, theme[ThemeSize.FramePadding].Y), Color(isChosen || isHovered ? ThemeColor.Text : ThemeColor.Muted, Opacity), choices[i]);
            at.X += size.X;
        }

        ImGui.EndDisabled();
        // One thing for whatever comes next to it.
        ImGui.SetCursorScreenPos(from);
        ImGui.Dummy(new Vector2(MathF.Max(at.X - from.X, 1), height));
        Remember(PanelControlKind.Choice, from, at + new Vector2(0, height));
        Hint(hint);
        return Take(ref value, chosen);
    }

    public bool Color(string id, ref uint value, string? label = null, string? hint = null)
    {
        Claim(id);
        Label(LabelOf(id, label));
        var (width, side, gap) = (ImGui.CalcItemWidth(), ImGui.GetFrameHeight(), theme[ThemeSize.ItemInnerSpacing].X);
        var popup = $"{id}/picker";
        ImGui.BeginDisabled(!IsEnabled);
        if (ImGui.ColorButton(Named("", $"{id}/square"), new Vector4(PartsOf(value), 1), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop,
                new Vector2(side, side)))
        {
            ImGui.OpenPopup(popup);
        }

        ImGui.EndDisabled();
        Hint(hint);
        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(MathF.Max(width - side - gap, 1));
        var text = WriteColor(value);
        var isTyped = Input(id, ref text, "#RRGGBB", false) && TryReadColor(text, out var typed) && Take(ref value, typed);
        Hint(hint);
        if (!ImGui.BeginPopup(popup))
        {
            return isTyped;
        }

        var parts = PartsOf(value);
        ImGui.BeginDisabled(!IsEnabled);
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 13);
        var isPicked = ImGui.ColorPicker3(Named("", "colour"), ref parts, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoSmallPreview
            | ImGuiColorEditFlags.DisplayRGB | ImGuiColorEditFlags.DisplayHSV);
        ImGui.EndDisabled();
        if (ImGui.IsItemActivated())
        {
            memory.BeginDrag(id, 0);
        }

        CloseWithEsc();
        ImGui.EndPopup();
        if (!isPicked || !IsEnabled || !Take(ref value, ColorFrom(parts)))
        {
            return isTyped;
        }

        IsContinuing = memory.Report(id);
        return true;

        static Vector3 PartsOf(uint color)
        {
            return new Vector3((color >> 16) & 0xFF, (color >> 8) & 0xFF, color & 0xFF) / 255;
        }

        static uint ColorFrom(Vector3 parts)
        {
            var bytes = Vector3.Clamp(parts, Vector3.Zero, Vector3.One) * 255;
            return ((uint)MathF.Round(bytes.X) << 16) | ((uint)MathF.Round(bytes.Y) << 8) | (uint)MathF.Round(bytes.Z);
        }
    }

    public bool Pictures(string id, ref string value, IReadOnlyList<PanelPicture> choices, string? label = null, int columns = 3)
    {
        Claim(id);
        if (LabelOf(id, label) is { Length: > 0 } text)
        {
            Heading(text);
        }

        var chosen = value;
        using (Columns(Math.Max(columns, 1)))
        {
            foreach (var choice in choices)
            {
                if (Picture(id, choice, choice.Value == value))
                {
                    chosen = choice.Value;
                }
            }
        }

        return Take(ref value, chosen);
    }

    public bool List(string id, int count, Action<int> row, (int Row, string Reason)? reveal = null, float tile = 0)
    {
        Claim(id);
        var size = Vector2.Max(new Vector2(Place(), ImGui.GetContentRegionAvail().Y), Vector2.One);
        var place = ImGui.GetCursorScreenPos();
        // One line of the list has this many of them. Room for the scroll bar is always kept, or the tiles would jump when it comes.
        var across = tile > 0 ? Math.Max((int)((size.X - theme[ThemeSize.ScrollbarSize].X) / tile), 1) : 1;
        var height = tile > 0 ? MathF.Round(tile * TilePicture + ImGui.GetFontSize() * 1.6f) : RowHeight;
        var lines = (count + across - 1) / across;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(theme[ThemeSize.ItemSpacing].X, 0));
        ImGui.BeginChild(Named("", id), size, ImGuiChildFlags.None, ImGuiWindowFlags.NoNavFocus);
        var isFreeClicked = false;
        var inside = OutsideOfColumns();
        try
        {
            if (reveal is var (wanted, reason) && memory.IsNewReason(id, reason) && wanted >= 0 && wanted < count)
            {
                Reveal(wanted / across * height, height, size.Y);
            }

            // Only what can be seen: with thousands of objects the others would cost more than the level itself.
            var first = Math.Clamp((int)(ImGui.GetScrollY() / height), 0, lines);
            var last = Math.Min(first + (int)(size.Y / height) + 2, lines);
            Space(first);
            _tile = tile > 0 ? new Vector2(MathF.Floor((size.X - theme[ThemeSize.ScrollbarSize].X) / across), height) : null;
            for (var i = first * across; i < Math.Min(last * across, count); i++)
            {
                if (i % across > 0)
                {
                    ImGui.SameLine(0, 0);
                }

                row(i);
            }

            Space(lines - last);
            isFreeClicked = IsEnabled && ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left)
                            && (tile > 0 || ImGui.GetMousePos().Y > ImGui.GetWindowPos().Y - ImGui.GetScrollY() + lines * height);
        }
        finally
        {
            _tile = null;
            inside.Dispose();
            ImGui.EndChild();
            ImGui.PopStyleVar(2);
        }

        Remember(PanelControlKind.List, place, place + size);
        return isFreeClicked;

        void Space(int rows)
        {
            if (rows > 0)
            {
                ImGui.Dummy(new Vector2(1, rows * height));
            }
        }

        static void Reveal(float top, float height, float space)
        {
            var scroll = ImGui.GetScrollY();
            if (top < scroll || top + height > scroll + space)
            {
                ImGui.SetScrollY(MathF.Max(top - space / 2, 0));
            }
        }
    }

    public void Scroll(string id, Action content, Action below, string? end = null)
    {
        ClaimScroll(id);
        var spacing = theme[ThemeSize.ItemSpacing].Y;
        var height = ImGui.GetContentRegionAvail().Y - memory.HeightBelow.GetValueOrDefault(id) - spacing;

        // In a very low panel the whole panel scrolls instead.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.BeginChild(Named("", id), new Vector2(Place(), MathF.Max(height, RowHeight * 3)), ImGuiChildFlags.None, ImGuiWindowFlags.NoNavFocus);
        var (left, inset) = (ImGui.GetScrollMaxY() - ImGui.GetScrollY(), _inset);
        var isAtEnd = left < 1;
        isAtEnd |= end != null && memory.IsNewReason(id, end);
        _inset = 0;
        try
        {
            content();
            if (isAtEnd)
            {
                ImGui.SetScrollHereY(1);
            }
        }
        finally
        {
            _inset = inset;
            ImGui.EndChild();
            ImGui.PopStyleVar();
        }

        var top = ImGui.GetCursorPosY();
        below();
        memory.HeightBelow[id] = MathF.Max(ImGui.GetCursorPosY() - top - spacing, 0);
    }

    public IDisposable Card(bool filled = false)
    {
        var padding = theme[ThemeSize.FramePadding].X;
        var before = filled ? padding * 2 : 0;
        if (filled)
        {
            // How high the plate is comes out only after what is on it.
            ImGui.Indent(before);
            ImGui.GetWindowDrawList().ChannelsSplit(2);
            ImGui.GetWindowDrawList().ChannelsSetCurrent(1);
        }

        var from = ImGui.GetCursorScreenPos();
        var width = MathF.Max(ImGui.GetContentRegionAvail().X - _inset, 1);
        ImGui.Dummy(new Vector2(1, 0));
        ImGui.Indent(padding);
        _inset += padding;
        return new Scope(() =>
        {
            _inset -= padding;
            ImGui.Unindent(padding);
            ImGui.Dummy(new Vector2(1, 0));
            var bottom = ImGui.GetItemRectMax().Y;
            var (list, to) = (ImGui.GetWindowDrawList(), new Vector2(from.X + width, bottom));
            if (!filled)
            {
                list.AddRect(from, to, Color(ThemeColor.Border), theme[ThemeSize.FrameRounding].X);
                return;
            }

            list.ChannelsSetCurrent(0);
            list.AddRectFilled(from, to, Color(ThemeColor.Raised), theme[ThemeSize.FrameRounding].X);
            list.ChannelsMerge();
            ImGui.Unindent(before);
        });
    }

    public RowAction Row(string id, string label, int depth = 0, bool selected = false, bool? expanded = null, string? hint = null, RowLook? look = null)
    {
        Claim(id);
        Last = PanelControlKind.Row;
        _last = null;
        var size = _tile ?? new Vector2(Place(), look?.IsRoomy == true ? MathF.Round(ImGui.GetFontSize() * (look.HasPicture ? 3.2f : 2)) : RowHeight);
        if (!ImGui.IsRectVisible(size))
        {
            ImGui.Dummy(size);
            return RowAction.None;
        }

        if (_tile != null)
        {
            return Tile(id, label, size, selected, hint, look);
        }

        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!IsEnabled);
        ImGui.SetNextItemAllowOverlap();
        var isClicked = ImGui.InvisibleButton(Named("", id), size);
        var isHovered = ImGui.IsItemHovered();
        Remember(PanelControlKind.Row, at, at + size);
        Hint(look?.Mark?.Text ?? hint);

        var isButtonPressed = false;
        var isButtonHovered = false;
        // Also while it is held down, when ImGui no longer counts the window as hovered: a button that vanishes is never let go.
        var isButtonShown = look?.Button is { } button && (button.IsAlwaysShown || isHovered
            || (ImGui.IsMouseHoveringRect(at, at + size) && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)));
        if (isButtonShown)
        {
            ImGui.SameLine(0, 0);
            ImGui.SetCursorScreenPos(new Vector2(at.X + size.X - size.Y, at.Y));
            isButtonPressed = ImGui.InvisibleButton(Named("", $"{id}/button"), new Vector2(size.Y, size.Y));
            isButtonHovered = ImGui.IsItemHovered();
            Hint(look!.Button!.Label);
        }

        ImGui.EndDisabled();

        var list = ImGui.GetWindowDrawList();
        if (selected || isHovered || isButtonHovered)
        {
            list.AddRectFilled(at, at + size - new Vector2(0, 1), selected ? Color(ThemeColor.Accent, isHovered ? 0.2f : 0.14f) : Color(ThemeColor.Field),
                theme[ThemeSize.FrameRounding].X);
        }

        var arrow = size.Y * 0.6f;
        var x = at.X + theme[ThemeSize.ItemInnerSpacing].X + depth * theme[ThemeSize.IndentSpacing].X;
        var opacity = look?.IsFaded == true ? 0.45f : Opacity;
        var middle = at.Y + size.Y / 2;
        if (expanded is { } isOpen)
        {
            PanelDrawing.Chevron(list, new Vector2(x + arrow / 2, middle), arrow * 0.27f, isOpen, Color(ThemeColor.Muted, opacity));
        }

        // What belongs together hangs on one line, from the arrow above it down to the last of it.
        for (var level = 0; level < depth; level++)
        {
            var line = MathF.Round(at.X + theme[ThemeSize.ItemInnerSpacing].X + level * theme[ThemeSize.IndentSpacing].X + arrow / 2);
            list.AddRectFilled(new Vector2(line, at.Y), new Vector2(line + 1, at.Y + size.Y), Color(ThemeColor.Pressed, 0.7f));
        }

        var right = at.X + size.X - (isButtonShown || look?.Mark != null ? size.Y : 0);
        if (look?.Mark is { } mark)
        {
            right -= 8;
            list.AddCircleFilled(new Vector2(right, middle), 3.5f, Color(mark.Color));
            right -= 8;
        }

        // The button takes its place while the mouse is there, so that nothing else moves.
        if (look?.Swatch is { } swatch && !isButtonShown)
        {
            var half = 5;
            var spot = new Vector2(MathF.Round(right - 9 - half), MathF.Round(middle));
            list.AddRectFilled(spot - new Vector2(half, half), spot + new Vector2(half, half), ImGuiTheme.PackedColorOf(swatch, opacity), 2);
            right -= size.Y;
        }

        if (look?.End is { Length: > 0 } last)
        {
            var small = ImGui.GetFontSize() * 0.8f;
            var wide = ImGui.CalcTextSize(last).X * 0.8f;
            list.AddText(ImGui.GetFont(), small, new Vector2(MathF.Round(right - wide - 8), MathF.Round(middle - small / 2 - 1)), Color(ThemeColor.Muted, opacity), last);
            right -= wide + 16;
        }

        for (var i = (look?.Keys.Count ?? 0) - 1; i >= 0; i--)
        {
            var name = look!.Keys[i];
            var small = ImGui.GetFontSize() * 0.78f;
            var text = ImGui.CalcTextSize(name) * 0.78f;
            var box = new Vector2(MathF.Round(Math.Max(text.X + 8, small + 5)), MathF.Round(small + 5));
            var corner = new Vector2(MathF.Round(right - box.X - (i == look.Keys.Count - 1 ? 8 : 3)), MathF.Round(middle - box.Y / 2));
            list.AddRectFilled(corner, corner + box, Color(ThemeColor.Pressed, opacity), Math.Min(theme[ThemeSize.FrameRounding].X, 3));
            list.AddText(ImGui.GetFont(), small, corner + new Vector2(MathF.Round((box.X - text.X) / 2), 2), Color(ThemeColor.Muted, opacity), name);
            right = corner.X - (i == 0 ? 8 : 0);
        }

        // There is nothing to fold away in a list to choose from, so it needs no room for arrows.
        var left = look?.IsRoomy == true && expanded == null ? x + 4 : x + arrow + theme[ThemeSize.ItemInnerSpacing].X;
        list.PushClipRect(at, new Vector2(right, at.Y + size.Y), true);
        if (look is { IsRoomy: true, HasPicture: true })
        {
            var high = size.Y - 8;
            Plate(list, new Vector2(left, at.Y + 4), new Vector2(left + MathF.Round(high * 1.6f), at.Y + 4 + high), look, opacity);
            left += MathF.Round(high * 1.6f) + 10;
        }
        else if (look?.Icon is { } icon)
        {
            PanelDrawing.Icon(list, icon, new Vector2(left + 7, middle), Color(selected ? ThemeColor.Accent : look.IconColor, opacity), 14);
            left += 20;
        }

        var font = ImGui.GetFontSize() * RowText;
        // Beside a picture there is room for two lines, and little for a long one.
        var isBelow = look is { IsRoomy: true, HasPicture: true, Note.Length: > 0 };
        var place = new Vector2(MathF.Round(left), MathF.Round(middle - (isBelow ? font : font / 2) - 1));
        var isMarked = look?.Marked.Count > 0;
        // With marked letters the others stay in the usual colour, or the marks would not be seen in the chosen row.
        list.AddText(ImGui.GetFont(), font, place, Color(selected && !isMarked ? ThemeColor.AccentHover : ThemeColor.Text, opacity), label);
        if (isMarked)
        {
            Mark(list, label, look!.Marked, place, font, Color(ThemeColor.Accent, opacity));
        }

        if (look?.Note is { Length: > 0 } note)
        {
            var from = isBelow ? place + new Vector2(0, font + 2) : place + new Vector2(MathF.Round(ImGui.CalcTextSize(label).X * RowText + 10), 0);
            list.AddText(ImGui.GetFont(), isBelow ? ImGui.GetFontSize() * 0.8f : font, from, Color(ThemeColor.Muted, opacity), note);
        }

        list.PopClipRect();
        if (isButtonShown)
        {
            PanelDrawing.Icon(list, look!.Button!.Icon, new Vector2(at.X + size.X - size.Y / 2, middle),
                Color(isButtonHovered ? ThemeColor.Text : ThemeColor.Muted), 15);
        }

        if (isButtonPressed || isButtonHovered)
        {
            return isButtonPressed ? RowAction.Button : RowAction.None;
        }

        return ActionOf(isClicked, isHovered, expanded != null && ImGui.GetMousePos().X < x + arrow);
    }

    // The marked letters once more, over the others and in another colour. Letters that follow each other are drawn as one piece.
    private static void Mark(ImDrawListPtr list, string label, IReadOnlyList<int> marked, Vector2 place, float size, uint color)
    {
        for (var i = 0; i < marked.Count;)
        {
            var (from, to) = (marked[i], marked[i] + 1);
            for (i++; i < marked.Count && marked[i] == to; i++)
            {
                to++;
            }

            if (from < 0 || to > label.Length)
            {
                return;
            }

            var left = from == 0 ? 0 : ImGui.CalcTextSize(label[..from]).X * RowText;
            var width = ImGui.CalcTextSize(label[from..to]).X * RowText;
            var at = new Vector2(place.X + left, place.Y);
            list.AddText(ImGui.GetFont(), size, at, color, label[from..to]);
            list.AddLine(at + new Vector2(0, size + 1), at + new Vector2(width, size + 1), color);
        }
    }

    private RowAction ActionOf(bool isClicked, bool isHovered, bool isOnArrow)
    {
        if (IsEnabled && isHovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            return isOnArrow ? RowAction.None : RowAction.Activate;
        }

        // When it is let go: pressing it closes a menu that is open.
        if (IsEnabled && isHovered && ImGui.IsMouseReleased(ImGuiMouseButton.Right))
        {
            return RowAction.Menu;
        }

        if (!isClicked || hand.IsBusy)
        {
            return RowAction.None;
        }

        var io = ImGui.GetIO();
        return isOnArrow ? RowAction.Toggle
            : io.KeyShift ? RowAction.Extend
            : io.KeyCtrl || io.KeySuper ? RowAction.Add
            : RowAction.Select;
    }

    // A row of a list of tiles: the picture, and the name below it.
    private RowAction Tile(string id, string label, Vector2 size, bool selected, string? hint, RowLook? look)
    {
        (IsContinuing, HasKeyboard) = (false, false);
        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!IsEnabled);
        var isClicked = ImGui.InvisibleButton(Named("", id), size);
        ImGui.EndDisabled();
        var isHovered = ImGui.IsItemHovered();
        var (from, to) = (at + new Vector2(2, 2), at + size - new Vector2(2, 2));
        Remember(PanelControlKind.Row, from, to);

        var list = ImGui.GetWindowDrawList();
        if (selected || isHovered)
        {
            list.AddRectFilled(from, to, selected ? Color(ThemeColor.Accent, isHovered ? 0.24f : 0.18f) : Color(ThemeColor.Hover), theme[ThemeSize.FrameRounding].X);
        }

        var opacity = look?.IsFaded == true ? 0.45f : Opacity;
        // A tile that is wider than asked for keeps its height, so its picture must end above the name.
        var foot = MathF.Round(MathF.Min(size.X * TilePicture, size.Y - ImGui.GetFontSize() * 1.6f));
        Plate(list, at + new Vector2(6, 6), at + new Vector2(size.X - 6, foot), look, opacity);

        if (look?.Mark is { } mark)
        {
            list.AddCircleFilled(new Vector2(to.X - 11, from.Y + 11), 3.5f, Color(mark.Color));
        }

        if (look?.Note is { Length: > 0 } note)
        {
            // On the lower edge of the picture, with something behind it so that it can be read on any.
            var font = ImGui.GetFontSize() * RowText;
            var bottom = at + new Vector2(6, foot);
            var text = Shorten(note, (size.X - 24) / RowText);
            list.AddRectFilled(bottom - new Vector2(0, font + 6), bottom + new Vector2(ImGui.CalcTextSize(text).X * RowText + 12, 0), Color(ThemeColor.Raised, 0.85f * opacity), theme[ThemeSize.FrameRounding].X);
            list.AddText(ImGui.GetFont(), font, new Vector2(bottom.X + 6, MathF.Round(bottom.Y - font - 3)), Color(ThemeColor.Muted, opacity), text);
        }

        var small = ImGui.GetFontSize() * RowText;
        var name = Shorten(label, (size.X - 10) / RowText);
        var width = ImGui.CalcTextSize(name).X * RowText;
        list.AddText(ImGui.GetFont(), small, new Vector2(MathF.Round(at.X + (size.X - width) / 2), MathF.Round(to.Y - small - 3)),
            Color(selected ? ThemeColor.AccentHover : ThemeColor.Text, opacity), name);
        Hint(look?.Mark?.Text ?? hint ?? (name == label ? null : label));
        return ActionOf(isClicked, isHovered, false);
    }

    // What a tile shows of the thing: a drawing, a picture, a colour or an icon, on a plate of always the same size.
    private void Plate(ImDrawListPtr list, Vector2 from, Vector2 to, RowLook? look, float opacity)
    {
        var (size, middle, rounding) = (to - from, (from + to) / 2, theme[ThemeSize.FrameRounding].X);
        list.AddRectFilled(from, to, look is { Picture: null, Drawing: null, Swatch: { } color } ? ImGuiTheme.PackedColorOf(color, opacity) : Color(ThemeColor.Field, opacity), rounding);
        if (look?.Drawing is { } draw)
        {
            list.PushClipRect(from, to, true);
            try
            {
                draw(new ImGuiCanvas(list, theme, from, size, null, false, isUpsideDown));
            }
            finally
            {
                list.PopClipRect();
            }
        }
        else if (look?.Picture is { Width: > 0, Height: > 0 } picture)
        {
            var (width, height) = ((float)picture.Width, (float)picture.Height);
            var white = ImGui.GetColorU32(new Vector4(1, 1, 1, opacity));
            if (width >= size.X && height >= size.Y && width / height is > 0.5f and < 2.5f)
            {
                var part = size / (new Vector2(width, height) * MathF.Max(size.X / width, size.Y / height));
                list.AddImageRounded(picture.Id, from, to, (Vector2.One - part) / 2, (Vector2.One + part) / 2, white, rounding);
                return;
            }

            // Small ones are not blown up more than twice: an icon of 16 pixels says more when it looks like one.
            var scale = MathF.Min(MathF.Min((size.X - 6) / width, (size.Y - 6) / height), 2);
            var half = new Vector2(MathF.Max(width * scale, 1), MathF.Max(height * scale, 1)) / 2;
            list.AddImage(picture.Id, middle - half, middle + half, Vector2.Zero, Vector2.One, white);
        }
        else if (look is { Icon: { } icon, Swatch: null })
        {
            PanelDrawing.Icon(list, icon, middle, Color(look.IconColor, opacity), size.Y * 0.42f);
        }
    }

    // The end stays, because that is where files differ: "brick_wa...01.png".
    private static string Shorten(string text, float room)
    {
        if (ImGui.CalcTextSize(text).X <= room)
        {
            return text;
        }

        var (low, high) = (0, text.Length - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            (low, high) = ImGui.CalcTextSize(Cut(middle)).X <= room ? (middle, high) : (low, middle - 1);
        }

        return Cut(low);

        string Cut(int letters)
        {
            var end = Math.Min(letters / 2, 7);
            return $"{text[..(letters - end)]}...{text[^end..]}";
        }
    }

    public bool Offer(PanelDrag item, bool isQuiet = false)
    {
        CheckOffer(item);
        return IsEnabled && _last is { IsHeld: true } && hand.Offer(item, isQuiet);
    }

    public PanelDrop? Accept(Func<PanelDrop, DropAnswer?> ask)
    {
        CheckAccept(ask);
        // While a view moves something all other panels are off, and only this one can say that it takes it.
        var isQuiet = hand.Item == null && hand.Quiet != null;
        if ((hand.Item ?? hand.Quiet) is not { } item || hand.IsAnswered || !(IsEnabled || isQuiet) || _last is not { } last || !ImGui.IsMouseHoveringRect(last.From, last.To)
            || !ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.NoPopupHierarchy | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
        {
            return null;
        }

        var at = ImGui.GetMousePos() - last.From;
        var drop = new PanelDrop(item, new Layer.Mathematics.Vector2(at.X, at.Y));
        var kind = Last;
        if (ask(drop) is not { } answer)
        {
            return null;
        }

        if (isQuiet)
        {
            if (!answer.IsRefused)
            {
                hand.PickUp();
            }

            return null;
        }

        hand.Answer(answer);
        if (answer.IsRefused)
        {
            return null;
        }

        // A canvas shows by itself what would happen in it.
        if (kind != PanelControlKind.Canvas)
        {
            ImGui.GetWindowDrawList().AddRect(last.From, last.To - new Vector2(0, 1), Color(ThemeColor.Accent), theme[ThemeSize.FrameRounding].X);
        }

        if (!hand.IsLetGo)
        {
            return null;
        }

        hand.Take();
        return drop;
    }

    // Drawn by the dock, which knows the place. So what was chosen comes a frame later.
    public string? PlaceMenu(string id, string title, bool open, Func<IReadOnlyList<PanelMenuItem>> items)
    {
        Claim(id);
        memory.Place = new PlaceLines(title, open && IsEnabled, items);
        var chosen = memory.PlaceChoice;
        memory.PlaceChoice = null;
        return chosen;
    }

    public string? Menu(string id, bool open, Func<IReadOnlyList<PanelMenuItem>> items, string? search = null)
    {
        Claim(id);
        var name = Named("", id);
        if (open && IsEnabled)
        {
            ImGui.OpenPopup(name);
            memory.Search = "";
        }

        if (!ImGui.IsPopupOpen(name))
        {
            return null;
        }

        // Before anything of ImGui is open, because this is code of the panel and may throw.
        var lines = items();
        string? chosen = null;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, search == null ? new Vector2(12, 8) : new Vector2(12, 5));
        if (search != null)
        {
            ImGui.SetNextWindowSizeConstraints(new Vector2(SearchWidth, 0), new Vector2(SearchWidth, ImGui.GetFontSize() * 24));
        }

        if (ImGui.BeginPopup(name, ImGuiWindowFlags.NoMove))
        {
            if (search != null)
            {
                lines = Found(lines, open, search, out chosen);
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var item = lines[i];
                if (item.StartsGroup && i > 0 && search == null)
                {
                    ImGui.Separator();
                }

                chosen = ImGui.MenuItem(Named(item.Label, item.Id), item.Keys, item.IsChosen, item.IsEnabled && IsEnabled) ? item.Id : chosen;
                Hint(item.Hint);
            }

            CloseWithEsc();
            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
        return chosen;
    }

    // The field on top of a long menu, and what is left of it. Names that begin with what was typed come first.
    private IReadOnlyList<PanelMenuItem> Found(IReadOnlyList<PanelMenuItem> items, bool isNew, string search, out string? chosen)
    {
        if (isNew)
        {
            ImGui.SetKeyboardFocusHere();
        }

        const int NotFound = 5;
        var typed = memory.Search;
        ImGui.SetNextItemWidth(-1);
        var isEntered = ImGui.InputTextWithHint("##search", search, ref typed, LongestText, ImGuiInputTextFlags.EnterReturnsTrue);
        memory.Search = typed;
        var words = typed.Trim();
        IReadOnlyList<PanelMenuItem> found = words.Length == 0 ? items
            : [.. items.Select(item => (item, rank: RankOf(item, words))).Where(pair => pair.rank < NotFound).OrderBy(pair => pair.rank).Select(pair => pair.item)];
        chosen = isEntered ? found.FirstOrDefault(item => item.IsEnabled)?.Id : null;
        if (isEntered)
        {
            ImGui.CloseCurrentPopup();
        }

        return found;

        static int RankOf(PanelMenuItem item, string words)
        {
            var others = item.Words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // Somebody who types the whole of another word for it means it: "press", or "W" for a key.
            return item.Label.Equals(words, StringComparison.CurrentCultureIgnoreCase) || others.Any(word => word.Equals(words, StringComparison.CurrentCultureIgnoreCase)) ? 0
                : item.Label.StartsWith(words, StringComparison.CurrentCultureIgnoreCase) ? 1
                : item.Label.Contains(words, StringComparison.CurrentCultureIgnoreCase) ? 2
                : others.Any(word => word.StartsWith(words, StringComparison.CurrentCultureIgnoreCase)) ? 3
                : item.Hint?.Contains(words, StringComparison.CurrentCultureIgnoreCase) == true ? 4 : NotFound;
        }
    }

    public void Canvas(string id, float height, Action<ICanvas> draw, string? description = null)
    {
        Claim(id);
        var width = Place();
        var size = new Vector2(width, MathF.Max(height > 0 ? height : ImGui.GetContentRegionAvail().Y, 1));
        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!IsEnabled);
        if (memory.Covered.Contains(id))
        {
            ImGui.SetNextItemAllowOverlap();
        }

        // All buttons, so that ImGui knows that a drag that began here is not for another control.
        ImGui.InvisibleButton(Named("", id), size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        ImGui.EndDisabled();
        Remember(PanelControlKind.Canvas, at, at + size);
        if (ImGui.IsItemActivated())
        {
            ImGui.SetKeyboardFocusHere(-1); // Takes the keyboard away from a text field.
        }

        var isActive = IsEnabled && ImGui.IsItemActive();
        var pointer = isActive || (IsEnabled && ImGui.IsItemHovered()) ? ImGui.GetMousePos() - at : (Vector2?)null;
        var list = IsOver ? ImGui.GetForegroundDrawList() : ImGui.GetWindowDrawList();
        list.PushClipRect(at, at + size, true);
        var canvas = new ImGuiCanvas(list, theme, at, size, pointer, isActive && ImGui.IsMouseDown(ImGuiMouseButton.Left), isUpsideDown, () => InputOn(id));
        try
        {
            draw(canvas);
        }
        finally
        {
            list.PopClipRect();
        }

        if (canvas.WantsKeyboard)
        {
            hand.Keep(_panel, IsEnabled && ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem));
        }

        _canvas = (id, at, size);
        AllowOn();
    }

    public IReadOnlyList<NodeAction> Nodes(string id, NodeGraph graph, NodeView view, NodeLive? live = null)
    {
        if (!memory.Boards.TryGetValue(id, out var board))
        {
            memory.Boards.Add(id, board = new NodeBoard(Language));
        }

        var actions = board.Show(this, id, graph, view, live);
        // For Accept: what comes last is the drawing, also when a value is typed on it.
        var (canvas, at, size) = _canvas;
        if (canvas == id)
        {
            (Last, _last) = (PanelControlKind.Canvas, (at, at + size, false));
        }

        return actions;
    }

    public override IDisposable On(Layer.Mathematics.Vector2 center, float width)
    {
        var scope = base.On(center, width);
        var (canvas, at, size) = _canvas;
        memory.Covered.Add(canvas);
        var half = new Vector2(width, ImGui.GetFrameHeight()) / 2;
        // Never outside, where it could not be seen and ImGui would make the panel larger for it.
        var place = Vector2.Clamp(at + new Vector2(center.X, center.Y) - half, at, Vector2.Max(at + size - half * 2, at));
        _on = (new Vector2(MathF.Round(place.X), MathF.Round(place.Y)), MathF.Min(width, size.X));
        return new Scope(() =>
        {
            _on = null;
            scope.Dispose();
            ImGui.SetCursorScreenPos(new Vector2(at.X, at.Y + size.Y));
            ImGui.Dummy(Vector2.Zero);
        });
    }

    public void Side(string id, float width, Action main, Action side, bool first = false)
    {
        ClaimScroll(id);
        var space = ImGui.GetContentRegionAvail() - new Vector2(_inset, 0);
        // In a panel too narrow for both side by side, one below the other: a drawing half as wide is of no use.
        var isBelow = space.X < 3 * width;
        var high = MathF.Floor(space.Y * 0.4f);
        var inset = _inset;
        _inset = 0;
        try
        {
            Narrow(first);
            if (first && !isBelow)
            {
                ImGui.SameLine(0, Gap * 3);
            }

            Part("main", isBelow ? new Vector2(space.X, space.Y - high - Gap) : new Vector2(space.X - width - Gap * (first ? 3 : 1), space.Y), ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse, main);
            if (!first && !isBelow)
            {
                ImGui.SameLine(0, Gap);
            }

            Narrow(!first);
        }
        finally
        {
            _inset = inset;
        }

        return;

        void Narrow(bool when)
        {
            if (when)
            {
                Part("side", isBelow ? new Vector2(space.X, high) : new Vector2(width, space.Y), ImGuiWindowFlags.None, side);
            }
        }

        void Part(string name, Vector2 size, ImGuiWindowFlags flags, Action content)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.BeginChild(Named("", $"{id}/{name}"), Vector2.Max(size, Vector2.One), ImGuiChildFlags.None, flags | ImGuiWindowFlags.NoNavFocus);
            ImGui.PopStyleVar();
            try
            {
                content();
            }
            finally
            {
                ImGui.EndChild();
            }
        }
    }

    // About the invisible button of the canvas, which is the last one for ImGui.
    private CanvasInput InputOn(string canvas)
    {
        var io = ImGui.GetIO();
        var isHovered = IsEnabled && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        MouseButton? pressed = null, held = null, released = null;
        var isDouble = false;
        foreach (var (button, native) in Buttons)
        {
            if (IsEnabled && ImGui.IsItemActivated() && ImGui.IsMouseClicked(native))
            {
                (pressed, memory.CanvasPress) = (button, (canvas, button));
                isDouble = ImGui.IsMouseDoubleClicked(native);
            }

            if (memory.CanvasPress != (canvas, button))
            {
                continue;
            }

            held = ImGui.IsMouseDown(native) ? button : null;
            if (held == null)
            {
                (released, memory.CanvasPress) = (IsEnabled ? button : null, null);
            }
        }

        // A menu is closed by the same Esc, and a field has the keyboard for itself.
        var hasKeyboard = IsEnabled && hand.Keyboard == _panel && !hand.IsOnWheel && !io.WantTextInput && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
        return new CanvasInput
        {
            Pressed = pressed, Held = held, Released = released, IsDoubleClick = isDouble,
            Wheel = isHovered && !fingers.IsTouchpadScroll ? io.MouseWheel : 0,
            Pan = isHovered ? fingers.PanDelta : default,
            Zoom = isHovered ? fingers.MagnificationDelta : 0,
            Shift = io.KeyShift, Command = io.KeyCtrl || io.KeySuper, Alt = io.KeyAlt,
            HasKeyboard = hasKeyboard, Keys = hasKeyboard ? PanelKeys.Pressed() : []
        };
    }

    private static readonly (MouseButton, ImGuiMouseButton)[] Buttons =
    [
        (MouseButton.Left, ImGuiMouseButton.Left), (MouseButton.Right, ImGuiMouseButton.Right), (MouseButton.Middle, ImGuiMouseButton.Middle)
    ];

    private static readonly PanelIcon Magnifier = new("search",
    [
        [.. Enumerable.Range(0, 25).Select(step => MathF.PI * step / 12).Select(turn => new Layer.Mathematics.Vector2(0.42f + 0.3f * MathF.Cos(turn), 0.42f + 0.3f * MathF.Sin(turn)))],
        [new Layer.Mathematics.Vector2(0.64f, 0.64f), new Layer.Mathematics.Vector2(0.9f, 0.9f)]
    ]);

    // Stands where several things have different numbers.
    private const string Differs = "–";

    // How wide a menu with a search is, whatever is found.
    private const float SearchWidth = 260;

    // A little smaller than other text: a list has many of them.
    private const float RowText = 0.85f;

    // The picture of a tile is as high as this part of its width.
    private const float TilePicture = 0.72f;

    // Whoever draws the panels sets the alpha to 1 when they are only off for a moment, so that they do not flicker.
    private float Opacity => IsEnabled ? 1 : MathF.Max(ImGui.GetStyle().DisabledAlpha, 0.5f);

    private static float RowHeight => MathF.Round(ImGui.GetFontSize() * 1.35f);

    private bool Picture(string id, PanelPicture choice, bool isChosen)
    {
        var size = new Vector2(Place(), ImGui.GetFontSize() * 4);
        var at = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!IsEnabled);
        var isPressed = ImGui.InvisibleButton(Named("", $"{id}/{choice.Value}"), size);
        ImGui.EndDisabled();
        var isHovered = ImGui.IsItemHovered();
        Hint(choice.Hint);

        var list = ImGui.GetWindowDrawList();
        var (rounding, opacity) = (theme[ThemeSize.FrameRounding].X, Opacity);
        list.AddRectFilled(at, at + size, isChosen ? Color(ThemeColor.Accent, 0.16f) : Color(isHovered ? ThemeColor.Hover : ThemeColor.Raised), rounding);
        if (isChosen)
        {
            list.AddRect(at, at + size, Color(ThemeColor.Accent, 0.9f), rounding);
        }

        list.PushClipRect(at, at + size, true);
        PanelDrawing.Icon(list, choice.Icon, at + new Vector2(size.X / 2, size.Y * 0.39f),
            Color(isChosen ? ThemeColor.Accent : ThemeColor.Text, isChosen ? opacity : opacity * 0.75f), size.Y * 0.58f);
        var font = ImGui.GetFontSize() * 0.72f;
        var width = ImGui.CalcTextSize(choice.Label).X * 0.72f;
        font *= MathF.Min((size.X - 6) / MathF.Max(width, 1), 1);
        width = MathF.Min(width, size.X - 6);
        list.AddText(ImGui.GetFont(), font, at + new Vector2(MathF.Round((size.X - width) / 2), MathF.Round(size.Y * 0.74f)),
            Color(isChosen ? ThemeColor.Accent : ThemeColor.Text, opacity), choice.Label);
        list.PopClipRect();
        return isPressed;
    }

    // Something to drag a number with: its label, or the letter of its axis. True while the mouse holds it.
    private bool Handle(string id, Vector2 size)
    {
        ImGui.BeginDisabled(!IsEnabled);
        ImGui.InvisibleButton(Named("", $"{id}/drag"), size);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered() || ImGui.IsItemActive())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
        }

        return IsEnabled && ImGui.IsItemActive();
    }

    // From where the value was when the button went down, so that nothing adds up and the way back leads to the same number.
    private bool Drag<T>(string id, ref T value, T? min, T? max, T step) where T : struct, INumber<T>
    {
        if (ImGui.IsItemActivated())
        {
            memory.BeginDrag(id, double.CreateSaturating(value));
        }

        // Less than two points are a click with an unsteady hand.
        var way = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left, 2).X;
        if (memory.Drag != id || (way == 0 && !memory.HasReported))
        {
            return false;
        }

        var steps = Math.Round(IsWhole<T>() ? way / PointsPerWhole : way);
        var wanted = T.CreateSaturating(Math.Round(memory.DragStart + steps * double.CreateSaturating(step), IsWhole<T>() ? 0 : 4));
        wanted = min is { } low && wanted < low ? low : wanted;
        wanted = max is { } high && wanted > high ? high : wanted;
        if (!Take(ref value, wanted))
        {
            return false;
        }

        IsContinuing = memory.Report(id);
        return true;
    }

    private bool Entry<T>(string id, ref T value, T? min, T? max, string? unit, int digits) where T : struct, INumber<T>
    {
        var text = IsWhole<T>() ? value.ToString(null, CultureInfo.InvariantCulture) : Shown(double.CreateSaturating(value), _on != null ? 3 : digits);
        var isOn = _on != null;
        var (at, size) = (ImGui.GetCursorScreenPos(), new Vector2(ImGui.CalcItemWidth(), ImGui.GetFrameHeight()));
        if (isOn)
        {
            var isPointed = IsEnabled && hand.Item == null && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, at + size);
            // Also when nothing points at it, because the line it belongs to runs behind it.
            ImGui.GetWindowDrawList().AddRectFilled(at, at + size, Color(isPointed || memory.Entry == id ? ThemeColor.Field : ThemeColor.Panel), theme[ThemeSize.FrameRounding].X);
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.ColorOf(theme, isPointed ? ThemeColor.AccentHover : ThemeColor.Accent));
        }

        var isTyped = Typed(id, text, unit, size.X, isOn ? 0.5f : 0, out _);
        if (isOn)
        {
            ImGui.PopStyleColor();
        }

        Frame(id, unit, at, at + size);
        if (!isTyped || !TryRead(_typed, unit, value, out T entered))
        {
            return false;
        }

        entered = min is { } low && entered < low ? low : entered;
        entered = max is { } high && entered > high ? high : entered;
        return Take(ref value, entered);
    }

    // What stands in the field for a number that was shown last, also while it is typed.
    private string _typed = "";

    /// <summary>A field for a number or a sum. While nobody types, the number stands where it is wanted: 0 is left, 1 is right.</summary>
    private bool Typed(string id, string shown, string? unit, float width, float align, out NumberChange change)
    {
        change = default;
        var padding = theme[ThemeSize.FramePadding];
        if (memory.Entry != id && align > 0)
        {
            var word = ImGui.CalcTextSize(shown.Length > 0 ? shown : Differs).X;
            padding.X = MathF.Max((width - word) * align - (align == 1 ? padding.X : 0), 0);
        }

        var isBare = align > 0;
        ImGui.SetNextItemWidth(width);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, padding);
        if (isBare)
        {
            ImGui.PushStyleColor(ImGuiCol.FrameBg, 0);
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, 0);
            ImGui.PushStyleColor(ImGuiCol.FrameBgActive, 0);
        }

        _typed = shown;
        var isDone = Input(id, ref _typed, shown.Length > 0 ? "" : Differs, false, ImGuiInputTextFlags.AutoSelectAll);
        if (isBare)
        {
            ImGui.PopStyleColor(3);
        }

        ImGui.PopStyleVar();
        memory.Entry = HasKeyboard ? id : memory.Entry == id ? null : memory.Entry;
        return isDone && NumberChange.TryParse(_typed, unit, out change);
    }

    // Around a field for a number while somebody types into it: red as long as what is there says nothing.
    private void Frame(string id, string? unit, Vector2 from, Vector2 to)
    {
        if (memory.Entry == id)
        {
            Outline(from, to, _typed.Trim().Length == 0 || NumberChange.TryParse(_typed, unit, out _) ? ThemeColor.Accent : ThemeColor.Problem);
        }
    }

    private void Outline(Vector2 from, Vector2 to, ThemeColor color)
    {
        ImGui.GetWindowDrawList().AddRect(from, to, Color(color, 0.8f), theme[ThemeSize.FrameRounding].X);
    }

    private static string Shown(double number, int digits)
    {
        return number.ToString(digits == 3 ? "0.###" : "0.####", CultureInfo.InvariantCulture) is var text && text == "-0" ? "0" : text;
    }

    // For Offer and Accept, which come after it.
    private void Remember(PanelControlKind kind, Vector2 from, Vector2 to)
    {
        (Last, _last) = (kind, (from, to, ImGui.IsItemActive()));
    }

    // Goes to where the next thing belongs, and says how wide it is. In a line that is as wide as it needs, and null means the rest.
    private float Place(float? needed = null)
    {
        (IsContinuing, HasKeyboard) = (false, false);
        if (_on is var (place, wide))
        {
            ImGui.SetCursorScreenPos(place);
            return wide;
        }

        if (IsLine)
        {
            var right = ImGui.GetCursorScreenPos().X + (Widest ?? ImGui.GetContentRegionAvail().X - _inset);
            if (!_isLineEmpty && ImGui.GetItemRectMax().X + Gap + (needed ?? LeastField * 1.5f) <= right)
            {
                ImGui.SameLine(0, Gap);
            }

            _isLineEmpty = false;
            return needed is { } width ? MathF.Min(width, Widest ?? width) : Math.Clamp(ImGui.GetContentRegionAvail().X - _inset, 1, WidestField);
        }

        if (ColumnCount == 0)
        {
            return MathF.Max(ImGui.GetContentRegionAvail().X - _inset, 1);
        }

        var column = _column++ % ColumnCount;
        if (column > 0)
        {
            ImGui.SameLine(_cells[column].Left);
        }

        return _cells[column].Width;
    }

    // The label, and then the place and width of the field. True while the label is dragged, which it can be with an id.
    private bool Label(string text, string? drag = null)
    {
        var width = Place();
        var left = ImGui.GetCursorPosX();
        var isHeld = false;
        // On a drawing, the line that it belongs to says what it is.
        if (text.Length > 0 && _on == null)
        {
            var needed = ImGui.CalcTextSize(text).X + Gap;
            var part = MathF.Min(width * LabelPart, LongestLabel);
            var isAbove = false;
            if (ColumnCount > 0 || IsLine)
            {
                part = MathF.Min(part, needed); // Side by side there is no room to give away.
            }
            else if (needed <= MathF.Max(width - LeastField, part))
            {
                // Under each other the fields line up, all behind the longest label.
                memory.WidestLabel = MathF.Max(memory.WidestLabel, needed);
                part = MathF.Max(MathF.Max(part, needed), MathF.Min(memory.LabelWidth, MathF.Max(width - LeastField, part)));
            }
            else
            {
                (isAbove, part) = (true, width);
            }

            var at = ImGui.GetCursorScreenPos();
            var size = new Vector2(MathF.Max(isAbove ? part : part - Gap / 2, 1), isAbove ? ImGui.GetTextLineHeight() : ImGui.GetFrameHeight());
            var isHot = false;
            if (drag == null)
            {
                ImGui.Dummy(size);
            }
            else
            {
                isHeld = Handle(drag, size);
                isHot = isHeld || ImGui.IsItemHovered();
            }

            var list = ImGui.GetWindowDrawList();
            list.PushClipRect(at, at + size, true);
            list.AddText(at + new Vector2(0, isAbove ? 0 : theme[ThemeSize.FramePadding].Y), Color(isHot ? ThemeColor.Text : ThemeColor.Muted, Opacity), text);
            list.PopClipRect();
            if (ColumnCount > 0 && needed > part)
            {
                Hint(text);
            }

            if (!isAbove)
            {
                ImGui.SameLine(left + part);
                width -= part;
            }
        }

        ImGui.SetNextItemWidth(MathF.Max(width, 1));
        return isHeld;
    }

    // True when the person is done, or after every letter when that is wanted.
    private bool Input(string id, ref string text, string placeholder, bool whileTyping, ImGuiInputTextFlags more = ImGuiInputTextFlags.None)
    {
        // ImGui counts bytes and cuts off what does not fit, so a longer text that is there already gets its room.
        var room = (uint)Math.Max(LongestText * 4, Encoding.UTF8.GetByteCount(text) + 1);
        var before = text;
        var (flags, end) = Returning(id);
        ImGui.BeginDisabled(!IsEnabled);
        var isChanged = ImGui.InputTextWithHint(Named("", id), placeholder, ref text, room, flags | more, end);
        ImGui.EndDisabled();
        Typing(id);
        if (!(whileTyping ? isChanged : ImGui.IsItemDeactivatedAfterEdit()) || text == before)
        {
            return false;
        }

        text = text.Length > LongestText ? text[..LongestText] : text;
        return true;
    }

    // A field that reports with Enter and not when it loses the keyboard.
    private bool Entry(string id, ref string text, string? placeholder, ImGuiInputTextFlags flags)
    {
        var (more, end) = Returning(id);
        ImGui.BeginDisabled(!IsEnabled);
        var room = (uint)Math.Max(LongestText * 4, Encoding.UTF8.GetByteCount(text) + 1);
        var isEntered = ImGui.InputTextWithHint(Named("", id), placeholder ?? "", ref text, room, flags | more | ImGuiInputTextFlags.EnterReturnsTrue, end);
        ImGui.EndDisabled();
        Typing(id);
        text = text.Length > LongestText ? text[..LongestText] : text;
        return isEntered;
    }

    // A field that gets the keyboard back goes on at its end. ImGui itself would select all of it, and the next letter would replace it.
    private unsafe (ImGuiInputTextFlags Flags, ImGuiInputTextCallback? End) Returning(string id)
    {
        return hand.Returns(_panel, id) ? (ImGuiInputTextFlags.CallbackAlways, ToEnd) : (ImGuiInputTextFlags.None, null);
    }

    private static unsafe int ToEnd(ImGuiInputTextCallbackData* data)
    {
        data->CursorPos = data->SelectionStart = data->SelectionEnd = data->BufTextLen;
        return 0;
    }

    private void Typing(string id)
    {
        HasKeyboard = ImGui.IsItemActive();
        if (HasKeyboard)
        {
            hand.Type(_panel, id);
            hand.Returned();
        }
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

        CloseWithEsc();
        return picked;
    }

    // ImGui does this by itself only with its keyboard navigation, which is off.
    private static void CloseWithEsc()
    {
        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            ImGui.CloseCurrentPopup();
        }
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
        return ImGuiTheme.PackedColorOf(theme[role], opacity);
    }
}
