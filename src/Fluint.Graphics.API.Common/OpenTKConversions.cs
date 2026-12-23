//
// OpenTKConversions.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     Between Fluint's vector types and the ones OpenTK's windowing uses.
/// </summary>
public static class OpenTKConversions
{
    public static Vector2 ToFluint(OpenTK.Mathematics.Vector2 value)
    {
        return new Vector2(value.X, value.Y);
    }

    public static Vector2i ToFluint(OpenTK.Mathematics.Vector2i value)
    {
        return new Vector2i(value.X, value.Y);
    }

    public static OpenTK.Mathematics.Vector2 ToOpenTK(Vector2 value)
    {
        return new OpenTK.Mathematics.Vector2(value.X, value.Y);
    }

    public static OpenTK.Mathematics.Vector2i ToOpenTK(Vector2i value)
    {
        return new OpenTK.Mathematics.Vector2i(value.X, value.Y);
    }
}
