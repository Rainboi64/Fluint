//
// WheelShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>The measures of the wheel, in points, and what the hand means.</summary>
internal static class WheelShape
{
    /// <summary>The ring is between these two, and what is behind one of its slices between the next two.</summary>
    public const float Inner = 42, Outer = 126, FanInner = Outer + 4, FanOuter = 212;

    /// <summary>Less than this from where the hand began means nothing in a quick movement that nobody has looked at.</summary>
    public const float Middle = 24;

    /// <summary>Less than this is no movement at all: the hand only shook while it pressed the key.</summary>
    public const float Shake = 8;

    /// <summary>What stands below the ring: how far below the middle, how high, and how far from each other.</summary>
    public const float AsideAt = FanOuter + 16, AsideHeight = 24, AsideWidth = 84;

    // So far back in what is behind a slice stays open, so that it does not flicker at the edge.
    private const float Back = 16;

    // Between the wheel and the border of the window.
    private const float Margin = 4;

    private const int Places = 8;

    // The widest that one of several behind a slice can be, and how far all of them can reach.
    private const float WidestStep = 0.44f, WidestFan = MathF.PI * 1.2f;

    /// <summary>Half of the angle that one place has.</summary>
    public const float HalfAngle = MathF.PI / Places;

    /// <summary>The angle of the middle of a place as ImGui counts: 0 is to the right, and it grows clockwise.</summary>
    public static float AngleOf(WheelPlace place)
    {
        return ((int)place - 2) * MathF.PI / 4;
    }

    /// <summary>How much of the circle one of so many behind a slice has.</summary>
    public static float StepOf(int count)
    {
        return Math.Min(WidestStep, WidestFan / Math.Max(count, 5));
    }

    /// <summary>The angle of one of those behind a slice. The one that is used most is straight on.</summary>
    public static float AngleOf(WheelPlace place, IReadOnlyList<WheelSlice> behind, int index)
    {
        return AngleOf(place) + (index - WheelContent.UsualOf(behind)) * StepOf(behind.Count);
    }

    /// <summary>Where the middle of the wheel is, so that all of it is in the window: at the mouse if it fits there.</summary>
    /// <param name="pointer">Where the mouse is.</param>
    /// <param name="corner">The upper left corner of the window.</param>
    /// <param name="size">How large that is.</param>
    /// <param name="outer">How far it reaches: <see cref="Outer" />, or <see cref="FanOuter" /> when something is behind it.</param>
    /// <param name="hasAside">Whether something stands below it.</param>
    /// <param name="uncovered">What should stay readable at the lower border of the window, or null. The wheel goes up for it when there is room.</param>
    public static Vector2 Fit(Vector2 pointer, Vector2 corner, Vector2 size, float outer = Outer, bool hasAside = false, (Vector2 From, Vector2 To)? uncovered = null)
    {
        var below = hasAside ? AsideAt + AsideHeight / 2 : outer;
        var middle = new Vector2(Fit(pointer.X, corner.X, size.X, outer, outer), Fit(pointer.Y, corner.Y, size.Y, outer, below));
        if (uncovered is not var (from, to) || middle.X + outer < from.X || middle.X - outer > to.X || middle.Y + below + Margin <= from.Y || middle.Y - outer >= to.Y)
        {
            return middle;
        }

        var higher = from.Y - below - Margin;
        return higher - outer - Margin >= corner.Y ? middle with { Y = higher } : middle;
    }

    private static float Fit(float at, float from, float size, float before, float after)
    {
        (before, after) = (before + Margin, after + Margin);
        return size < before + after ? from + size / 2 : Math.Clamp(at, from + before, from + size - after);
    }

    /// <summary>The middle of one of those that stand below the ring, seen from the middle of it.</summary>
    public static Vector2 AsideOf(int index, int count)
    {
        return new Vector2((index - (count - 1) / 2f) * AsideWidth, AsideAt);
    }

    /// <summary>Which of those below the ring the hand is on, or null.</summary>
    public static int? AsideUnder(Vector2 way, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var away = Vector2.Abs(way - AsideOf(i, count));
            if (away.X <= AsideWidth / 2 && away.Y <= AsideHeight / 2)
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>The place in a direction, however far it goes, or null in the middle.</summary>
    public static WheelPlace? At(Vector2 way, float middle = Middle)
    {
        return way.Length() < middle ? null : (WheelPlace)(((int)MathF.Round(MathF.Atan2(way.Y, way.X) / (MathF.PI / 4)) + 2 + Places) % Places);
    }

    /// <summary>Which of those behind a slice is in a direction, or null when the hand is not that far out or beside all of them.</summary>
    public static int? Behind(Vector2 way, WheelPlace place, IReadOnlyList<WheelSlice> behind, bool isOpen)
    {
        if (way.Length() <= (isOpen ? Outer - Back : Outer))
        {
            return null;
        }

        var angle = MathF.Atan2(way.Y, way.X);
        var (best, nearest) = ((int?)null, StepOf(behind.Count) / 2 + 1e-4f);
        for (var i = 0; i < behind.Count; i++)
        {
            var away = MathF.Abs(MathF.IEEERemainder(angle - AngleOf(place, behind, i), MathF.Tau));
            (best, nearest) = away <= nearest ? (i, away) : (best, nearest);
        }

        return best;
    }
}
