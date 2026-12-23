//
// PaneLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map;

/// <summary>Divides the space between the four views, and moves the borders between them.</summary>
public sealed class PaneLayout(MapState state)
{
    /// <summary>The space between two views, in points.</summary>
    public const float Gap = 4;

    private const float Smallest = 0.12f;

    private Vector2 _position;
    private Vector2 _size;

    /// <summary>Whether the mouse is on, or dragging, the upright and the level border.</summary>
    public (bool X, bool Y) Hot
    {
        get;
        private set;
    }

    public bool IsDragging
    {
        get;
        private set;
    }

    /// <summary>Calculates where every view goes. A view that is not shown is not in the result.</summary>
    public void Arrange(Vector2 position, Vector2 size)
    {
        (_position, _size) = (position, size);
        state.SplitX = Math.Clamp(state.SplitX, Smallest, 1 - Smallest);
        state.SplitY = Math.Clamp(state.SplitY, Smallest, 1 - Smallest);
        state.Panes.Clear();
        if (state.Maximised is { } single)
        {
            state.Panes[single] = new MapPane(position, size);
            return;
        }

        // Whole points, so that no view is drawn between two pixels and gets blurred.
        var left = MathF.Round((size.X - Gap) * state.SplitX);
        var top = MathF.Round((size.Y - Gap) * state.SplitY);
        var right = size.X - Gap - left;
        var bottom = size.Y - Gap - top;
        state.Panes[LevelView.Top] = new MapPane(position, new Vector2(left, top));
        state.Panes[LevelView.Perspective] = new MapPane(position + new Vector2(left + Gap, 0), new Vector2(right, top));
        state.Panes[LevelView.Front] = new MapPane(position + new Vector2(0, top + Gap), new Vector2(left, bottom));
        state.Panes[LevelView.Side] = new MapPane(position + new Vector2(left + Gap, top + Gap), new Vector2(right, bottom));
    }

    public LevelView? At(Vector2 point)
    {
        return state.Panes.Where(pane => pane.Value.Contains(point)).Select(pane => (LevelView?)pane.Key).FirstOrDefault();
    }

    /// <summary>Lets the mouse move the borders. True when it is busy with one, so that nothing else reacts.</summary>
    public bool Update(Vector2 pointer, bool isPressed, bool isHeld, bool isAvailable)
    {
        if (IsDragging && isHeld)
        {
            var at = (pointer - _position) / Vector2.Max(_size, Vector2.One);
            state.SplitX = Hot.X ? Math.Clamp(at.X, Smallest, 1 - Smallest) : state.SplitX;
            state.SplitY = Hot.Y ? Math.Clamp(at.Y, Smallest, 1 - Smallest) : state.SplitY;
            return true;
        }

        IsDragging = false;
        Hot = default;
        if (!isAvailable || state.Maximised != null || !new MapPane(_position, _size).Contains(pointer)
            || !state.Panes.TryGetValue(LevelView.Top, out var corner))
        {
            return false;
        }

        // Where the two borders cross, both move.
        var center = corner.Position + corner.Size + new Vector2(Gap, Gap) * 0.5f;
        Hot = (Math.Abs(pointer.X - center.X) <= Gap, Math.Abs(pointer.Y - center.Y) <= Gap);
        IsDragging = isPressed && (Hot.X || Hot.Y);
        return Hot.X || Hot.Y;
    }
}
