//
// SectionChoice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>Cuts a view open with a plane: the key and the lines of the menu for it, and the handles that move it.</summary>
/// <remarks>
///     The plane is <see cref="MapViewInfo.Section" />, so it is in the layout of the panels like the look of a view, and the level knows nothing about it.
///     While somebody drags it only the state follows. The layout hears about it once, at the end, so it is one step for Undo there.
/// </remarks>
/// <param name="map">The editor.</param>
/// <param name="change">Gives a view something else in the layout of the person, which keeps it. Null when there is no layout.</param>
/// <param name="texts">Null for English.</param>
public sealed class SectionChoice(MapController map, Action<string, MapViewInfo>? change = null, ILocalizationManager? texts = null)
{
    // The plate beside the words in the corner, see ViewCorner.
    private const float Top = 4, Height = 21, Padding = 7, Gap = 4;

    // How long the arrows are, how close the mouse has to be to one, and how far it has to go on the plate for one step of the grid.
    private const float Arrow = 26, Reach = 12, PerStep = 10;

    // A hand that shakes a little while it clicks does not mean to drag.
    private const float Shake = 3;

    // How close the mouse has to be before a finished picture shows something of it.
    private const float Near = 60;

    private readonly Dictionary<string, ViewSection> _last = [];
    private readonly Dictionary<string, (float From, float To)> _plates = [];
    private (string View, ViewSection Start, Vector3? Handle, Vector2 From, float Grabbed, bool IsMoving)? _hand;

    /// <summary>Whether somebody drags the plane.</summary>
    public bool IsDragging => _hand != null;

    public ViewSection? Of(string view)
    {
        return map.State.Views.GetValueOrDefault(view)?.Section;
    }

    /// <summary>On, where it was the last time or else through the middle, and off again. A view that is not shown stays as it is.</summary>
    public void Toggle(string view)
    {
        if (map.ViewOf(view) == null)
        {
            return; // Another panel fills the window. Nobody would see what the key has done.
        }

        if (Of(view) is { } now)
        {
            _last[view] = now;
            Set(view, null);
        }
        else
        {
            Set(view, _last.TryGetValue(view, out var last) ? last : Usual(view));
        }
    }

    /// <summary>Along the face that is under the mouse. What is in front of it is cut away.</summary>
    public void AlongFace(string view)
    {
        if (view == map.View.Id && map.PointedView == view && map.PickSurface(map.Pointer) is { Id.IsNone: false } hit)
        {
            Set(view, ViewSection.Through(hit.Point, hit.Direction));
            return;
        }

        map.Say(texts.Text("section.no_face", "There is no face under the mouse."));
    }

    /// <summary>Gives a view a plane, or none.</summary>
    public void Set(string view, ViewSection? section)
    {
        if (map.State.Views.TryGetValue(view, out var before) && before.Section != section)
        {
            Keep(view, before with { Section = section });
        }
    }

    /// <summary>Whether looks that can do so show in this view what is behind something else.</summary>
    public void ToggleHidden(string view)
    {
        if (map.State.Views.TryGetValue(view, out var before))
        {
            Keep(view, before with { ShowsHidden = !before.ShowsHidden });
        }
    }

    private void Keep(string view, MapViewInfo now)
    {
        change?.Invoke(view, now);
        map.State.Views[view] = now;
    }

    /// <summary>Where a plane begins: across the direction in which one looks, through the middle of the selection or of the level, with the side of the viewer cut away.</summary>
    /// <param name="view">The view.</param>
    /// <param name="axis">Across which axis. Null for the one that the view looks along most.</param>
    internal ViewSection Usual(string view, LevelAxis? axis = null)
    {
        var forward = map.ViewOf(view)!.Forward;
        var across = (int)(axis ?? (LevelAxis)Enumerable.Range(0, 3).MaxBy(i => Math.Abs(forward[i])));
        var box = map.SelectionBounds ?? map.Scene.VisibleBounds() ?? new LevelBounds(Vector3.Zero, Vector3.Zero);
        var normal = Vector3.Zero;
        normal[across] = forward[across] > 0 ? -1 : 1;
        // On the grid, but not so that everything or nothing is cut away.
        var at = box.Center;
        var snapped = Snapping.Snap(at[across], map.Session.Grid.Size);
        at[across] = snapped > box.Min[across] && snapped < box.Max[across] ? snapped : at[across];
        return ViewSection.Through(at, normal);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The menu
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The lines for the menu of a view, below those of the looks.</summary>
    internal IReadOnlyList<PanelMenuItem> Items(string view)
    {
        var section = Of(view);
        var axis = section?.Axis;
        return
        [
            new PanelMenuItem("section", texts.Text("section.title", "Cut open"), map.Keys.NameOf(MapKeys.Section), StartsGroup: true)
            {
                IsChosen = section != null, Hint = texts.Text("section.hint", "Cuts this view with a plane, so that one sees inside. The level stays as it is.")
            },
            .. Enum.GetValues<LevelAxis>().Select(which => new PanelMenuItem($"section.{Letter(which)}", texts.Text("section.across", "Cut across {0}", Letter(which)))
            {
                IsChosen = section != null && axis == which
            }),
            new PanelMenuItem("section.face", texts.Text("section.face", "Cut along the picked face"), IsEnabled: PickedFace() != null)
            {
                Hint = texts.Text("section.face.hint", "For a face that is picked in Edit mode. {0} cuts along the one under the mouse.", map.Keys.NameOf(MapKeys.SectionFace))
            },
            new PanelMenuItem("section.flip", texts.Text("section.flip", "Cut away the other side"), IsEnabled: section != null),
            new PanelMenuItem("hidden_lines", texts.Text("section.hidden_lines", "Hidden lines"), StartsGroup: true)
            {
                IsChosen = map.State.Views.GetValueOrDefault(view)?.ShowsHidden == true,
                Hint = texts.Text("section.hidden_lines.hint", "In the look Lines: what is behind something else, thin and dashed.")
            }
        ];
    }

    /// <summary>Does what a line of the menu says. False when it is none of these.</summary>
    internal bool Choose(string view, string item)
    {
        switch (item)
        {
            case "section":
                Toggle(view);
                return true;
            case "section.face":
                if (PickedFace() is { } face)
                {
                    Set(view, face);
                }

                return true;
            case "section.flip":
                Set(view, Of(view)?.Flipped);
                return true;
            case "hidden_lines":
                ToggleHidden(view);
                return true;
        }

        foreach (var axis in Enum.GetValues<LevelAxis>())
        {
            if (item == $"section.{Letter(axis)}")
            {
                Set(view, Usual(view, axis));
                return true;
            }
        }

        return false;
    }

    private static string Letter(LevelAxis axis)
    {
        return "xyz"[(int)axis].ToString();
    }

    private ViewSection? PickedFace()
    {
        if (map.Edit.Block is not { } block || map.Session.Selection.Picked.Where(element => element.Kind == ElementKind.Faces).Take(2).ToList() is not [var picked])
        {
            return null;
        }

        for (var i = 0; i < block.Faces.Length; i++)
        {
            if (ElementPicker.FaceOf(block, i) == picked)
            {
                return ViewSection.Through(block.Points[block.Faces[i].Corners[0]], block.Faces[i].Normal);
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // In the view
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>How much of the top of a view the words in its corner take, together with where it is cut.</summary>
    internal float EndIn(string view)
    {
        return _plates.TryGetValue(view, out var plate) ? plate.To : map.Corner?.WidthIn(view) ?? 0;
    }

    /// <summary>What to grab the plane by, and where it is. In a finished picture only while the mouse is near.</summary>
    /// <param name="painter">For the view.</param>
    /// <param name="isFinished">Whether it is a finished picture.</param>
    internal void Draw(IMapPainter painter, bool isFinished)
    {
        var view = painter.View;
        if (view.Section is not { } section)
        {
            _plates.Remove(view.Id);
            return;
        }

        var held = _hand is { } hand && hand.View == view.Id ? _hand : null;
        var frame = FrameOf(section, view);
        var pointer = painter.Pointer;
        if (!isFinished || held != null || (pointer is { } near && (IsNearPlate(view.Id, near) || frame.Handles.Any(handle => IsNear(view, section, handle, near, Near)))))
        {
            DrawPlane(painter, section, frame, held?.Handle);
            DrawPlate(painter, section, held is { Handle: null });
        }
        else
        {
            // Where it would be, so that the mouse can come near it.
            PlaceOf(painter, section);
        }
    }

    /// <summary>Whether a click there is for this.</summary>
    internal bool IsAt(MapView view, Vector2 point)
    {
        return view.Section is { } section && (IsOnPlate(view.Id, point) || HandleAt(view, section, point) != null);
    }

    /// <summary>The button went down where <see cref="IsAt" /> said so.</summary>
    internal void Click(MapView view, Vector2 point)
    {
        if (view.Section is { } section)
        {
            var handle = HandleAt(view, section, point);
            _hand = (view.Id, section, handle, point, handle is { } at ? Along(view, at, section.Normal, point) : 0, false);
        }
    }

    /// <summary>The button is held.</summary>
    internal void Drag(MapView view, Vector2 point)
    {
        if (_hand is not { } hand || hand.View != view.Id || (!hand.IsMoving && Vector2.Distance(point, hand.From) < Shake) || !map.State.Views.TryGetValue(view.Id, out var info) || info.Section == null)
        {
            return;
        }

        _hand = hand with { IsMoving = true };
        var step = map.GridStep;
        var start = hand.Start;
        // On its axis, in the direction in which the coordinate grows.
        var way = start.Axis is { } axis ? MathF.Sign(start.Normal[(int)axis]) : 1;
        var by = hand.Handle is { } handle ? (Along(view, handle, start.Normal, point) - hand.Grabbed) * way
            : MathF.Round((point.X - hand.From.X) / PerStep) * Math.Max(step, 0.01f);
        if (!float.IsFinite(by))
        {
            return;
        }

        // The other way round askew: there is no grid out there, so it goes in whole steps from where it was.
        var position = start.Axis == null ? start.Position + Snapping.Snap(by, step) : Snapping.Snap(start.Position + by, step);
        map.State.Views[view.Id] = info with { Section = WithinLevel(start, start.At(MathF.Round(position, 4))) };
    }

    // Outside of the level it would cut nothing, or everything, and be hard to find again. A plane that was put there with numbers can come back.
    private ViewSection WithinLevel(ViewSection start, ViewSection moved)
    {
        if (map.Scene.VisibleBounds() is not { } box)
        {
            return moved;
        }

        var (low, high) = (float.PositiveInfinity, float.NegativeInfinity);
        foreach (var corner in box.Corners())
        {
            var at = Vector3.Dot(corner, start.Normal);
            (low, high) = (Math.Min(low, at), Math.Max(high, at));
        }

        return moved with { Distance = Math.Clamp(moved.Distance, Math.Min(low, start.Distance), Math.Max(high, start.Distance)) };
    }

    /// <summary>The button was let go. True when it was only a click on the plate, which opens the menu.</summary>
    internal bool Release()
    {
        if (_hand is not { } hand)
        {
            return false;
        }

        _hand = null;
        if (hand.IsMoving && map.State.Views.TryGetValue(hand.View, out var now) && now.Section != hand.Start)
        {
            change?.Invoke(hand.View, now);
        }

        return !hand.IsMoving && hand.Handle == null;
    }

    /// <summary>Puts it back to where it was before the drag. False when there is none.</summary>
    internal bool GiveUp()
    {
        if (_hand is not { } hand)
        {
            return false;
        }

        _hand = null;
        if (map.State.Views.TryGetValue(hand.View, out var now))
        {
            map.State.Views[hand.View] = now with { Section = hand.Start };
        }

        return true;
    }

    // How far a point of the screen is along the arrow of a handle, in metres. Where one looks along the arrow itself nothing can be said.
    private static float Along(MapView view, Vector3 handle, Vector3 direction, Vector2 point)
    {
        var ray = view.RayAt(point);
        var (towards, between) = (Vector3.Dot(ray.Direction, direction), ray.Origin - handle);
        var straight = 1 - towards * towards;
        return straight < 1e-4f ? float.NaN : (Vector3.Dot(between, direction) - towards * Vector3.Dot(between, ray.Direction)) / straight;
    }

    private readonly record struct Frame(Vector3[] Corners, Vector3[] Handles, bool IsLine);

    // The plane as a rectangle around the level, or as one line where it is seen from the side. In a flat view that looks straight at it there is nothing to show.
    private Frame FrameOf(ViewSection section, MapView view)
    {
        var towards = Math.Abs(Vector3.Dot(view.Forward, section.Normal));
        if ((view.IsFlat && towards > 0.999f) || map.Scene.VisibleBounds() is not { } box)
        {
            return new Frame([], [], false);
        }

        var (across, along) = section.Directions();
        var (low, high) = (new Vector2(float.PositiveInfinity, float.PositiveInfinity), new Vector2(float.NegativeInfinity, float.NegativeInfinity));
        foreach (var corner in box.Corners())
        {
            var at = new Vector2(Vector3.Dot(corner, across), Vector3.Dot(corner, along));
            (low, high) = (new Vector2(Math.Min(low.X, at.X), Math.Min(low.Y, at.Y)), new Vector2(Math.Max(high.X, at.X), Math.Max(high.Y, at.Y)));
        }

        var margin = Math.Max(Math.Max(high.X - low.X, high.Y - low.Y) * 0.03f, 0.1f);
        (low, high) = (low - new Vector2(margin, margin), high + new Vector2(margin, margin));
        Vector3[] corners = [At(low.X, low.Y), At(high.X, low.Y), At(high.X, high.Y), At(low.X, high.Y)];
        if (view.IsFlat && towards < 0.001f)
        {
            // Two of the four are behind the others.
            var sides = Math.Abs(Vector3.Dot(across, view.Forward)) > 0.999f ? (corners[0], corners[3]) : (corners[0], corners[1]);
            return new Frame([sides.Item1, sides.Item2], [sides.Item1, sides.Item2], true);
        }

        // In the middle of the side that is closest to the viewer. While somebody drags it stays that side, because it is remembered.
        var middles = Enumerable.Range(0, 4).Select(i => (corners[i] + corners[(i + 1) % 4]) / 2).ToList();
        var eye = view.IsFlat ? view.Camera.Target - view.Forward * 1000 : view.Camera.Position;
        return new Frame(corners, [middles.MinBy(middle => Vector3.DistanceSquared(middle, eye))], false);

        Vector3 At(float u, float v)
        {
            return section.Normal * section.Distance + across * u + along * v;
        }
    }

    private static (Vector2 At, Vector2 Way)? OnScreen(MapView view, ViewSection section, Vector3 handle)
    {
        var step = view.IsFlat ? view.Camera.Zoom * 20 : Vector3.Distance(view.Camera.Position, handle) * 0.02f;
        if (!view.TryToScreen(handle, out var at) || !view.TryToScreen(handle + section.Normal * step, out var to) || Vector2.Distance(at, to) < 0.5f)
        {
            return null;
        }

        return (at, (to - at) / Vector2.Distance(at, to));
    }

    private static bool IsNear(MapView view, ViewSection section, Vector3 handle, Vector2 point, float reach)
    {
        if (OnScreen(view, section, handle) is not var (at, way))
        {
            return false;
        }

        var along = Math.Clamp(Vector2.Dot(point - at, way), -Arrow, Arrow);
        return Vector2.Distance(at + way * along, point) < reach;
    }

    private Vector3? HandleAt(MapView view, ViewSection section, Vector2 point)
    {
        foreach (var handle in FrameOf(section, view).Handles)
        {
            if (IsNear(view, section, handle, point, Reach))
            {
                return handle;
            }
        }

        return null;
    }

    private void DrawPlane(IMapPainter painter, ViewSection section, Frame frame, Vector3? held)
    {
        CanvasColor quiet = (CanvasColor)ThemeColor.Accent with { Opacity = 0.6f };
        var view = painter.View;
        if (frame.IsLine && view.TryToScreen(frame.Corners[0], out var from) && view.TryToScreen(frame.Corners[1], out var to))
        {
            Chain(painter, from, to, quiet);
        }
        else
        {
            for (var i = 0; i < frame.Corners.Length && !frame.IsLine; i++)
            {
                painter.Line(frame.Corners[i], frame.Corners[(i + 1) % frame.Corners.Length], quiet, 1);
            }
        }

        // The one that is held moves with the plane, and may not be the closest one any more.
        IEnumerable<Vector3> handles = held is { } start && !frame.IsLine ? [start + section.Normal * (section.Distance - Vector3.Dot(start, section.Normal))] : frame.Handles;
        foreach (var handle in handles)
        {
            if (OnScreen(view, section, handle) is not var (at, way))
            {
                continue;
            }

            var isHot = held != null || (_hand == null && painter.Pointer is { } pointer && IsNear(view, section, handle, pointer, Reach));
            CanvasColor color = isHot ? ThemeColor.Text : ThemeColor.Accent;
            var side = new Vector2(-way.Y, way.X);
            painter.Line(at - way * (Arrow - 7), at + way * (Arrow - 7), color, 1.6f);
            foreach (var end in (ReadOnlySpan<float>)[-1, 1])
            {
                var tip = at + way * Arrow * end;
                painter.Triangle(tip, tip - way * end * 8 + side * 4, tip - way * end * 8 - side * 4, color);
            }

            if (isHot)
            {
                painter.Label(at + side * (side.X < 0 ? -1 : 1) * 14 + new Vector2(30, 0), TextOf(section), ThemeColor.Text);
            }
        }
    }

    // A long dash, a short one, and so on: the line that says in every drawing where it is cut.
    private static void Chain(IMapPainter painter, Vector2 from, Vector2 to, CanvasColor color)
    {
        const float dash = 14, gap = 4, dot = 3;
        var length = Vector2.Distance(from, to);
        // Not more pieces than can be seen.
        var way = (to - from) / Math.Max(length, 0.001f);
        var first = Math.Max(0, MathF.Floor((-Vector2.Dot(from, way) - painter.Size.Length()) / (dash + gap * 2 + dot))) * (dash + gap * 2 + dot);
        for (var at = first; at < length && at < first + painter.Size.Length() * 3; at += dash + gap * 2 + dot)
        {
            painter.Line(from + way * at, from + way * Math.Min(at + dash, length), color, 1.4f);
            if (at + dash + gap < length)
            {
                painter.Line(from + way * (at + dash + gap), from + way * Math.Min(at + dash + gap + dot, length), color, 1.4f);
            }
        }
    }

    private void DrawPlate(IMapPainter painter, ViewSection section, bool isHeld)
    {
        var (from, to) = PlaceOf(painter, section);
        var isHot = isHeld || (painter.Pointer is { } pointer && IsOnPlate(painter.View.Id, pointer) && _hand == null);
        painter.Fill(new Vector2(from, Top), new Vector2(to, Top + Height), isHot ? ThemeColor.Hover : ThemeColor.Backdrop, isHot ? 0.95f : 0.6f, 1);
        painter.Text(new Vector2(from + Padding, Top + 3), TextOf(section), isHot ? ThemeColor.Text : ThemeColor.Accent);
    }

    private (float From, float To) PlaceOf(IMapPainter painter, ViewSection section)
    {
        var from = (map.Corner?.WidthIn(painter.View.Id) ?? 0) + Gap;
        return _plates[painter.View.Id] = (from, from + Padding * 2 + painter.WidthOf(TextOf(section)));
    }

    private bool IsOnPlate(string view, Vector2 point)
    {
        return _plates.TryGetValue(view, out var plate) && point.X >= plate.From && point.X < plate.To && point.Y >= Top && point.Y < Top + Height;
    }

    private bool IsNearPlate(string view, Vector2 point)
    {
        return _plates.TryGetValue(view, out var plate) && point.X < plate.To + Near && point.Y < Top + Height + Near;
    }

    private string TextOf(ViewSection section)
    {
        var at = Snapping.Metres(section.Position);
        return section.Axis is { } axis ? texts.Text("section.at", "Cut {0} {1}", Letter(axis), at) : texts.Text("section.askew", "Cut {0}", at);
    }
}
