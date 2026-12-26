//
// PanelHand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Numerics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>What the person has picked up from one panel and not let go yet. One for all panels.</summary>
/// <remarks>
///     Not the dragging of ImGui: that ends when the control it began on is switched off or scrolled away, and both happen here. A view
///     that shows what would be placed switches the other panels off for that time.
/// </remarks>
internal sealed class PanelHand
{
    // Less is a click with an unsteady hand.
    private const float LeastWay = 4;

    private DropAnswer? _answer;
    private int _frame = -1;
    private bool _isSpent;
    private string? _keyboard;
    private int _keptIn = -10;
    private DropAnswer? _shown;
    private PanelDrag? _offered;

    // The field with the keyboard and when it said so; what had it before an overlay; and the field that gets it back.
    private (string Panel, string Control, int Frame) _typing = ("", "", -10);
    private (string? Canvas, (string, string)? Field) _lent;
    private (string, string)? _returning;
    private bool _isAsked;

    public PanelDrag? Item
    {
        get;
        private set;
    }

    /// <summary>What a control has offered quietly one frame ago, see <see cref="IPanelUi.Offer" />.</summary>
    public PanelDrag? Quiet
    {
        get;
        private set;
    }

    /// <summary>Whether the mouse button is down, or comes up now, for something else than a click.</summary>
    public bool IsBusy => Item != null || _isSpent;

    /// <summary>Whether a control has said something about it in this frame. Then nobody else is asked.</summary>
    public bool IsAnswered => _answer != null;

    public bool IsLetGo => Item != null && ImGui.IsMouseReleased(ImGuiMouseButton.Left);

    /// <summary>The panel with the canvas that has the keyboard, or null when nobody asked for it.</summary>
    public string? Keyboard => ImGui.GetFrameCount() - _keptIn <= 1 ? _keyboard : null;

    /// <summary>Whether the wheel is open. The canvas keeps the keyboard, but hears nothing.</summary>
    public bool IsOnWheel
    {
        get;
        set;
    }

    /// <summary>This panel shows a canvas that wants the keyboard.</summary>
    /// <param name="panel">Its id.</param>
    /// <param name="isPointed">Whether the mouse is on the panel, so that a click now means it.</param>
    public void Keep(string panel, bool isPointed)
    {
        if (isPointed && IsClicked)
        {
            _keyboard = panel;
        }

        if (_keyboard == panel)
        {
            _keptIn = ImGui.GetFrameCount();
        }
    }

    /// <summary>The person is typing into this field. Said on every frame while they do.</summary>
    public void Type(string panel, string control)
    {
        _typing = (panel, control, ImGui.GetFrameCount());
    }

    /// <summary>Something else needs the keyboard for a while.</summary>
    public void Lend()
    {
        _lent = (Keyboard, ImGui.GetFrameCount() - _typing.Frame <= 1 ? (_typing.Panel, _typing.Control) : null);
    }

    /// <summary>The keyboard goes back to the canvas or the field that had it.</summary>
    public void GiveBack()
    {
        if (_lent.Canvas != null)
        {
            (_keyboard, _keptIn) = (_lent.Canvas, ImGui.GetFrameCount());
        }

        (_returning, _isAsked) = (_lent.Field, false);
        _lent = default;
    }

    /// <summary>Asked by every field before it is drawn: whether it gets the keyboard back now.</summary>
    public bool Returns(string panel, string control)
    {
        if (_returning != (panel, control))
        {
            return false;
        }

        if (!_isAsked)
        {
            _isAsked = true;
            ImGui.SetKeyboardFocusHere();
        }

        return true;
    }

    /// <summary>The field has the keyboard again, or the person wants something else by now.</summary>
    public void Returned()
    {
        _returning = null;
    }

    private static bool IsClicked => ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)
                                                                                  || ImGui.IsMouseClicked(ImGuiMouseButton.Middle);

    /// <summary>Before every panel; does something only for the first one of a frame.</summary>
    public void Begin(ThemeValues theme)
    {
        if (_frame == ImGui.GetFrameCount())
        {
            return;
        }

        _frame = ImGui.GetFrameCount();
        (_shown, _answer) = (_answer, null);
        (Quiet, _offered) = (_offered, null); // Who takes it may be drawn before who offers it.
        if (IsClicked)
        {
            _keyboard = null; // The panel that was meant takes it again in this frame.
            _returning = null;
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            (Item, _isSpent) = (null, false);
        }
        else if (Item != null && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            (Item, _isSpent) = (null, true);
        }

        if (Item != null)
        {
            // What was answered one frame ago: the control that is asked in this one may be drawn last.
            Draw(theme, Item.Label, _shown);
            ImGui.SetMouseCursor(_shown is { IsRefused: false } ? ImGuiMouseCursor.Hand : ImGuiMouseCursor.NotAllowed);
        }
    }

    /// <summary>The mouse was pressed on a control that offers this, and is still down.</summary>
    /// <returns>Whether it is in the hand now.</returns>
    public bool Offer(PanelDrag item, bool isQuiet)
    {
        if (!IsBusy && ImGui.IsMouseDragging(ImGuiMouseButton.Left, LeastWay))
        {
            if (isQuiet)
            {
                _offered = item;
            }
            else
            {
                Item = item;
            }
        }

        return Item == item;
    }

    /// <summary>The mouse is over a control that takes what was offered quietly.</summary>
    public void PickUp()
    {
        Item ??= Quiet;
    }

    public void Answer(DropAnswer answer)
    {
        _answer = answer;
    }

    public void Take()
    {
        (Item, _isSpent) = (null, true);
    }

    private static void Draw(ThemeValues theme, string label, DropAnswer? answer)
    {
        var list = ImGui.GetForegroundDrawList();
        var (font, size) = (ImGui.GetFont(), ImGui.GetFontSize() * 0.85f);
        var text = answer?.Text ?? "";
        var padding = theme[ThemeSize.FramePadding];
        var wrap = size * 24;
        var small = size / ImGui.GetFontSize();
        var (first, second) = (ImGui.CalcTextSize(label) * small, text == "" ? Vector2.Zero : ImGui.CalcTextSize(text, false, wrap / small) * small);
        var plate = new Vector2(MathF.Max(first.X, second.X) + padding.X * 2, first.Y + second.Y + padding.Y * 2);
        // Beside the mouse, and never outside of the window.
        var at = Vector2.Max(Vector2.Min(ImGui.GetMousePos() + new Vector2(16, 14), ImGui.GetIO().DisplaySize - plate), Vector2.Zero);
        list.AddRectFilled(at, at + plate, ImGuiTheme.PackedColorOf(theme[ThemeColor.Raised], 0.96f), theme[ThemeSize.FrameRounding].X);
        list.AddRect(at, at + plate, ImGuiTheme.PackedColorOf(theme[ThemeColor.Border], 1), theme[ThemeSize.FrameRounding].X);
        var inside = at + new Vector2(padding.X, padding.Y);
        list.AddText(font, size, inside, ImGuiTheme.PackedColorOf(theme[ThemeColor.Text], 1), label);
        if (text != "")
        {
            list.AddText(font, size, inside + new Vector2(0, first.Y),
                ImGuiTheme.PackedColorOf(theme[answer!.IsRefused ? ThemeColor.Problem : ThemeColor.Muted], 1), text, wrap);
        }
    }
}
