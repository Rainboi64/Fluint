//
// PanelDock.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>Shows a <see cref="PanelLayout" /> with the docking of ImGui, and finds out what the person did to it with the mouse.</summary>
internal sealed class PanelDock(PanelLayout layout, IPanelHost host, ITheme theme, ILocalizationManager? texts)
{
    // ImGui needs this many frames until a layout, or the end of a drag, is in its text.
    private const int Settling = 3;

    private const float Smallest = 16;

    private readonly PanelHandle _handle = new(theme);
    private readonly PlaceMenu _menu = new(layout, host, theme, texts);
    private readonly DockText _text = new();
    private readonly List<(string Id, string Name, bool IsView, bool IsTall)> _windows = [];
    private PanelArrangement? _applied;
    private (PanelArrangement Of, string? Alone, PanelGlimpse Glimpse, PanelArrangement Shown)? _alone;
    private PanelArrangement? _before;
    private bool _appliesAgain;
    private Vector2 _corner;
    private string? _focused;

    // What the mouse took last. Without it, one panel that goes past another looks the same as the other going past it.
    private string? _held;
    private int _readIn;
    private int _sinceApplied;
    private Vector2 _size;

    // The panel that is tall because the person types in it, or has done so and still has the mouse there.
    private string? _tall;

    // The whole arrangement, when only a part of it was applied.
    private PanelArrangement? _whole;

    public void Draw(PanelFrame frame)
    {
        ImGuiFile.TurnOff();
        var (corner, size) = (new Vector2(frame.Position.X, frame.Position.Y), new Vector2(frame.Size.X, frame.Size.Y));
        var isResized = size != _size && _applied?.Floating.Count > 0;
        (_corner, _size) = (corner, size);

        ImGui.SetCursorScreenPos(corner);
        ImGui.DockSpace(DockText.Space, size);
        if (_applied is { } applied)
        {
            Follow(_whole != null);
            applied = _applied ?? applied;
            Draw(frame, applied);
        }

        // At the end, because ImGui prepares windows of their own for this only between two frames. Not in the middle of a drag.
        var wanted = WantedFor(layout.Alone);
        if (_applied != null && PanelTree.HasSamePlaces(wanted, _applied) && !isResized && !_appliesAgain)
        {
            return;
        }

        if (_applied == null || (!frame.IsHeld && !ImGui.IsMouseDown(ImGuiMouseButton.Left)))
        {
            Apply(wanted);
        }
    }

    private void Draw(PanelFrame frame, PanelArrangement applied)
    {
        // Asked once per frame: every title is looked up in the language of the person.
        _windows.Clear();
        foreach (var id in PanelTree.PanelsOf(applied))
        {
            var panel = host.Find(id);
            _windows.Add((id, DockText.WindowOf(id, layout.TitleOf(id, panel)), panel?.IsView == true, panel?.IsTallWhileTyping == true));
        }

        // Twice: what the mouse is on has to be known before the first panel is drawn. To ImGui the second time costs almost nothing.
        // ImGui says only the first time that the person has clicked the cross on a tab.
        string? pointed = null;
        string? closed = null;
        string? typed = null;
        _focused = null;
        _menu.Begin();
        foreach (var (id, name, isView, _) in _windows)
        {
            // A menu of the panel is a child of it for ImGui, but what is clicked there is not meant for what lies below.
            var isShown = Window(id, name, isView, out var isOpen);
            if (!IsSingle(id))
            {
                _menu.Watch(id, isShown);
            }

            if (isShown && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.NoPopupHierarchy
                                                                                                    | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
            {
                pointed = id;
            }

            _focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) ? id : _focused;
            closed = isOpen ? closed : id;
            ImGui.End();
        }

        if (pointed != null)
        {
            layout.Use(pointed);
        }

        // What is below the handle is not meant when somebody takes it.
        var isBlocked = frame.Update?.Invoke(_handle.IsTaken || _menu.IsTaken ? null : pointed) ?? false;
        _handle.Begin();
        foreach (var (id, name, isView, isTall) in _windows)
        {
            var isVisible = Window(id, name, isView, out var isOpen);
            var isSingle = isVisible && IsSingle(id);
            if (isSingle && _handle.Take())
            {
                _menu.Ask(id, _handle.Below);
            }

            _held = _handle.IsHeld && isSingle ? id : _held;

            // A new window has no size yet in its first frame, and a view would fit the level into nothing.
            if (isVisible && ImGui.GetContentRegionAvail() is { X: > Smallest, Y: > Smallest })
            {
                var isDisabled = isBlocked && !isView;
                // Only for a moment, so it does not turn pale.
                ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, isDisabled ? 1 : ImGui.GetStyle().DisabledAlpha);
                ImGui.BeginDisabled(isDisabled);
                host.Draw(id, frame.Fingers);
                typed = isTall && ImGui.GetIO().WantTextInput && ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows) ? id : typed;
                ImGui.EndDisabled();
                ImGui.PopStyleVar();
            }

            if (isSingle)
            {
                _handle.Draw();
            }

            _menu.Draw(id, isVisible, frame.IsHeld || isBlocked);
            ImGui.End();
            if ((!isOpen || id == closed) && !frame.IsHeld)
            {
                layout.Close(id, PanelLayout.Person);
            }
        }

        _held = _menu.Pressed ?? _held;
        _menu.End();
        Grow(typed, pointed);
        return;

        // Alone in its place, so that it has no tab.
        bool IsSingle(string id)
        {
            return ImGui.IsWindowDocked() && PanelTree.TabsOf(applied, id) is { Panels.Count: 1 };
        }

        bool Window(string id, string name, bool isView, out bool isOpen)
        {
            isOpen = true;
            var flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNavFocus;
            ImGui.SetNextWindowSizeConstraints(new Vector2(120, 80), new Vector2(float.MaxValue, float.MaxValue));
            if (isView)
            {
                flags |= ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            }

            // The one that is left has no cross: there would be nothing in its place.
            var isShown = layout.Alone == id || layout.IsOnly(id) ? ImGui.Begin(name, flags) : ImGui.Begin(name, ref isOpen, flags);
            if (isView)
            {
                ImGui.PopStyleVar();
            }

            return isShown;
        }
    }

    // Not small again while the mouse is on it: what the person is about to click would move away.
    private void Grow(string? typed, string? pointed)
    {
        if (typed != null)
        {
            (_tall, layout.Glimpse) = (typed, layout.Glimpse with { Tall = typed });
        }
        else if (_tall is { } tall && pointed != tall)
        {
            _tall = null;
            layout.Glimpse = layout.Glimpse.Tall == tall ? layout.Glimpse with { Tall = null } : layout.Glimpse;
        }
    }

    // What to show now. Kept, because "is this another one" is asked on every frame.
    private PanelArrangement WantedFor(string? alone)
    {
        var all = layout.Arrangement;
        if (alone == null && layout.Glimpse == PanelGlimpse.None)
        {
            return all;
        }

        if (_alone is not { } known || !PanelTree.HasSamePlaces(known.Of, all) || known.Alone != alone || known.Glimpse != layout.Glimpse)
        {
            _alone = known = (all, alone, layout.Glimpse, layout.Seen(alone == null ? all : PanelTree.Alone(all, alone, panel => layout.IsAmong(all, panel))));
        }

        return known.Shown;
    }

    private void Apply(PanelArrangement wanted)
    {
        // ImGui brings the tab with the focus to the front, whatever the text says.
        if (_focused != null && PanelTree.TabsOf(wanted, _focused) is { } tabs && PanelTree.FrontOf(tabs) != _focused)
        {
            ImGui.SetWindowFocus(null);
        }

        ImGui.LoadIniSettingsFromMemory(_text.Write(Inside(wanted, out _), _corner, _size, theme.Current[ThemeSize.WindowBorderSize].X + 1));
        // A tab that ImGui has not drawn before comes behind those it knows, even if the text says that it is in front. The next frame it knows all.
        _appliesAgain = _applied != null && !_appliesAgain && PanelTree.PanelsOf(wanted).Except(PanelTree.PanelsOf(_applied)).Any();
        (_applied, _before, _readIn, _sinceApplied) = (wanted, null, 0, 0);
        _whole = ReferenceEquals(wanted, layout.Arrangement) ? null : layout.Arrangement;
    }

    // The mouse button went down: this is how it was before. It came up: is it different now?
    private void Follow(bool isPart)
    {
        if (++_sinceApplied <= Settling)
        {
            return;
        }

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _before = Read();
            if (!isPart && PanelTree.HasSamePlaces(_applied!, layout.Arrangement) && PanelTree.IsAlike(_before, _applied!, true))
            {
                // Only sizes, because the window got another one.
                Adopt(_before, false);
            }
        }

        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left) && _before != null)
        {
            _readIn = Settling;
        }

        if (_readIn == 0 || --_readIn > 0 || ImGui.IsMouseDown(ImGuiMouseButton.Left) || _before is not { } before)
        {
            return;
        }

        // The layout was changed by somebody else meanwhile. That one counts.
        if (!isPart && !PanelTree.HasSamePlaces(_applied!, layout.Arrangement))
        {
            return;
        }

        var now = Read();
        if (isPart)
        {
            if (!PanelTree.IsAlike(now, before, false))
            {
                _applied = Outdated; // What is shown only for now cannot be rearranged.
            }
            else if (PanelTree.HasSamePlaces(_whole!, layout.Arrangement) && PanelTree.Updated(layout.Arrangement, before, now) is var next && !ReferenceEquals(next, layout.Arrangement))
            {
                layout.Adopt(next, true);
            }

            return;
        }

        if (!PanelTree.IsAlike(now, before, false))
        {
            now = Inside(now, out _);
            // A place that had no tabs does not know that the new one is in front.
            var moved = MovedIn(before, now, _held);
            layout.Follow(PanelTree.Front(now, moved), moved);
            // Applied once more: a hole that a panel left behind closes, and tabs come and go with the number of panels in a place.
            _applied = Outdated;
        }
        else if (IsResized(before, now))
        {
            now = Inside(now, out var isOutside);
            layout.Follow(now, null);
            _applied = isOutside ? Outdated : layout.Arrangement;
        }
        else if (!PanelTree.IsAlike(now, before, true))
        {
            Adopt(now, true);
        }
    }

    // Not what anybody wants, so the next frame applies what they do want.
    private static PanelArrangement Outdated => new(null);

    private void Adopt(PanelArrangement now, bool save)
    {
        layout.Adopt(now, save);
        _applied = layout.Arrangement;
    }

    private PanelArrangement Read()
    {
        return _text.Read(ImGui.SaveIniSettingsToMemory(), [.. PanelTree.PanelsOf(_applied!)], _corner);
    }

    // The one panel without which both are the same. With several tabs at once it is the first.
    private static string MovedIn(PanelArrangement before, PanelArrangement now, string? held)
    {
        var all = PanelTree.PanelsOf(now).OrderBy(panel => panel == held ? 0 : 1).ToList();
        return all.FirstOrDefault(panel => PanelTree.IsAlike(PanelTree.Without(before, panel), PanelTree.Without(now, panel), false))
               ?? all.First(panel => PanelTree.SpotOf(before, panel) != PanelTree.SpotOf(now, panel));
    }

    private static bool IsResized(PanelArrangement before, PanelArrangement now)
    {
        return Differs(before.Main, now.Main) || before.Floating.Zip(now.Floating).Any(pair => pair.First with { Area = pair.Second.Area } != pair.Second
                                                                                              || Differs(pair.First.Area, pair.Second.Area));

        static bool Differs(PanelArea? one, PanelArea? other)
        {
            return one is PanelSplit a && other is PanelSplit b
                                       && (MathF.Abs(a.Share - b.Share) > 0.0005f || Differs(a.First, b.First) || Differs(a.Second, b.Second));
        }
    }

    // A window that covers the menu, or that nobody can reach any more, is no use.
    private PanelArrangement Inside(PanelArrangement all, out bool isChanged)
    {
        var floating = all.Floating.Select(window =>
        {
            var (width, height) = (MathF.Min(window.Width, _size.X), MathF.Min(window.Height, _size.Y));
            return window with
            {
                X = Math.Clamp(window.X, 0, _size.X - width), Y = Math.Clamp(window.Y, 0, _size.Y - height), Width = width, Height = height
            };
        }).ToList();
        isChanged = !floating.SequenceEqual(all.Floating);
        return isChanged ? all with { Floating = floating } : all;
    }
}

/// <summary>The layout is in the database, so ImGui must not keep a file of its own in the folder Fluint was started from.</summary>
internal static unsafe class ImGuiFile
{
    public static void TurnOff()
    {
        ImGui.GetIO().NativePtr->IniFilename = null;
    }
}
