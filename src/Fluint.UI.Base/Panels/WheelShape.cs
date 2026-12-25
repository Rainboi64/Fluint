//
// WheelShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Numerics;
using Fluint.Layer.UI.Panels;

namespace Fluint.UI.Base.Panels;

/// <summary>The measures of the wheel, in points, and which place the hand means.</summary>
internal static class WheelShape
{
    public const float Inner = 44, Outer = 122;

    /// <summary>Less than this from where the hand began means nothing.</summary>
    public const float Middle = 24;

    // Between the wheel and the border of the window.
    private const float Margin = 4;

    private const int Places = 8;

    /// <summary>Half of the angle that one place has.</summary>
    public const float HalfAngle = MathF.PI / Places;

    /// <summary>The angle of the middle of a place as ImGui counts: 0 is to the right, and it grows clockwise.</summary>
    public static float AngleOf(WheelPlace place)
    {
        return ((int)place - 2) * MathF.PI / 4;
    }

    /// <summary>Where the middle of the wheel is, so that all of it is in the window: at the mouse if it fits there.</summary>
    public static Vector2 Fit(Vector2 pointer, Vector2 corner, Vector2 size)
    {
        return new Vector2(Fit(pointer.X, corner.X, size.X), Fit(pointer.Y, corner.Y, size.Y));
    }

    private static float Fit(float at, float from, float size)
    {
        const float reach = Outer + Margin;
        return size < reach * 2 ? from + size / 2 : Math.Clamp(at, from + reach, from + size - reach);
    }

    /// <summary>The place in the direction of the mouse, however far it went, or null in the middle.</summary>
    public static WheelPlace? At(Vector2 middle, Vector2 pointer)
    {
        var way = pointer - middle;
        return way.Length() < Middle ? null : (WheelPlace)(((int)MathF.Round(MathF.Atan2(way.Y, way.X) / (MathF.PI / 4)) + 2 + Places) % Places);
    }
}
