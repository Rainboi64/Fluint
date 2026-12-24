//
// TextureMapping.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>What a texture is fixed to.</summary>
public enum TextureSpace
{
    /// <summary>
    ///     To the world. Neighbouring blocks continue each other's pattern, and resizing or moving a block shows
    ///     more or another part of the pattern instead of dragging it along.
    /// </summary>
    World,

    /// <summary>To the object ("texture lock"). The pattern moves and turns with it.</summary>
    Object
}

/// <summary>Along which directions a texture is laid out.</summary>
public enum TextureAlign
{
    /// <summary>
    ///     Along the two axes the face is closest to. Walls, floors and ceilings that touch match up; a slope is
    ///     textured as if seen straight from the front, so the pattern stretches on it.
    /// </summary>
    Axis,

    /// <summary>Along the face itself. No stretching on slopes, but no guaranteed match with a neighbour.</summary>
    Face
}

/// <summary>
///     How the texture lies on a face. It stores the rule, not the coordinates of every corner, so the
///     coordinates are always right after the face was moved, cut or resized. (<i>Planar projection</i>.)
/// </summary>
/// <remarks>
///     The texture coordinate u grows to the right and v upwards, as seen from the front of the face; on floors
///     and ceilings "upwards" is north. It is measured in metres of the texture at its own size; the image of a material says how
///     many of those it covers, see <see cref="Materials.MaterialImage.CoordinateAt" />. Without a size it is one metre, and the
///     coordinate counts repeats. So nothing here changes when the material gets another image. This is OpenGL's direction for v;
///     glTF's v grows downwards and its exporter converts.
/// </remarks>
public sealed record TextureMapping
{
    public static TextureMapping Default
    {
        get;
    } = new();

    public TextureSpace Space
    {
        get;
        init;
    }

    public TextureAlign Align
    {
        get;
        init;
    }

    /// <summary>
    ///     Makes the texture larger, across and up: 2 is twice its own size. For a texture of one metre it is the metres of one
    ///     repeat. A negative number mirrors it.
    /// </summary>
    public Vector2 Scale
    {
        get;
        init;
    } = new(1, 1);

    /// <summary>Moves the texture left and down, in metres of its own size: for one of a metre, 0.5 is half a repeat.</summary>
    public Vector2 Offset
    {
        get;
        init;
    }

    /// <summary>Turns the texture counter-clockwise, in degrees.</summary>
    public float Rotation
    {
        get;
        init;
    }

    /// <summary>The texture coordinate of a point on a face.</summary>
    /// <param name="point">The point, relative to the object.</param>
    /// <param name="normal">The face's normal, relative to the object.</param>
    /// <param name="pose">Where the object is.</param>
    public (double U, double V) Project(Double3 point, Double3 normal, Pose pose)
    {
        if (Space == TextureSpace.World)
        {
            point = pose.ToWorld(point);
            normal = pose.DirectionToWorld(normal);
        }

        var (right, up) = Directions(normal);
        var across = Double3.Dot(point, right);
        var along = Double3.Dot(point, up);

        if (Rotation != 0)
        {
            // Turning the texture one way is the same as turning the coordinates the other way.
            var (sin, cos) = Math.SinCos(-Rotation * Math.PI / 180);
            sin = Math.Abs(sin) < 1e-12 ? 0 : sin; // Quarter turns are exact.
            cos = Math.Abs(cos) < 1e-12 ? 0 : cos;
            (across, along) = (across * cos - along * sin, across * sin + along * cos);
        }

        return (across / Scale.X + Offset.X, along / Scale.Y + Offset.Y);
    }

    public bool Equals(TextureMapping? other)
    {
        return ReferenceEquals(this, other)
               || (other is not null && Space == other.Space && Align == other.Align
                   && Exact.Same(Scale, other.Scale) && Exact.Same(Offset, other.Offset)
                   && Rotation.Equals(other.Rotation));
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Space, Align, Scale.X, Scale.Y, Offset.X, Offset.Y, Rotation);
    }

    private (Double3 Right, Double3 Up) Directions(Double3 normal)
    {
        var side = LevelAxes.Nearest(normal.ToVector3());
        Double3 up = side is LevelDirection.Up or LevelDirection.Down
            ? LevelDirection.North.ToVector()
            : LevelDirection.Up.ToVector();

        if (Align == TextureAlign.Axis)
        {
            return (Double3.Cross(up, side.ToVector()), up);
        }

        // Lean "up" into the plane of the face by removing the part of it that sticks out.
        up = (up - normal * Double3.Dot(up, normal)).Normalized();
        return (Double3.Cross(up, normal), up);
    }
}
