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

        var (right, up, _) = Directions(normal);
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

    /// <summary>
    ///     This mapping with another size, turn and offset, so that the texture lies on a face as <paramref name="before" /> laid it.
    ///     What cannot be the same, such as a pattern that leans to one side, comes as close as it can.
    /// </summary>
    /// <param name="before">How it lay.</param>
    /// <param name="point">Any point of the face, relative to the object. There it is exactly the same.</param>
    /// <param name="normal">The normal then, relative to the object.</param>
    /// <param name="pose">Where the object was.</param>
    /// <param name="map">Where a point of the object went to, relative to the object as it is now, for example by a stretch.</param>
    /// <param name="newNormal">The normal now, relative to the object.</param>
    /// <param name="newPose">Where the object is.</param>
    public TextureMapping LyingAs(TextureMapping before, Double3 point, Double3 normal, Pose pose, Func<Double3, Double3> map, Double3 newNormal, Pose newPose)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(map);

        // The steps on the face that lead from one repeat to the next, where they went, and what they are for this mapping.
        var facing = before.Space == TextureSpace.World ? pose.DirectionToWorld(normal) : normal;
        var (right, up, side) = before.Directions(facing);
        var (sin, cos) = Math.SinCos(before.Rotation * Math.PI / 180);
        var place = map(point);
        var (newRight, newUp, _) = Directions(Space == TextureSpace.World ? newPose.DirectionToWorld(newNormal) : newNormal);
        var across = Follow(cos * before.Scale.X, sin * before.Scale.X);
        var along = Follow(-sin * before.Scale.Y, cos * before.Scale.Y);

        var sign = before.Scale.Y < 0 ? -1 : 1;
        var turn = Math.Atan2(-sign * along.X, sign * along.Y);
        var (newSin, newCos) = Math.SinCos(turn);
        var result = this with
        {
            Rotation = (float)Math.Round(turn * 180 / Math.PI, 4) + 0f, // Never -0.
            Scale = new Vector2(Size(across.X * newCos + across.Y * newSin), Size(along.Y * newCos - along.X * newSin)),
            Offset = default
        };
        var (u, v) = before.Project(point, normal, pose);
        var (newU, newV) = result.Project(place, newNormal, newPose);
        return result with { Offset = new Vector2((float)(u - newU), (float)(v - newV)) };

        (double X, double Y) Follow(double x, double y)
        {
            var step = right * x + up * y;
            step -= side * (Double3.Dot(step, facing) / Double3.Dot(side, facing)); // Back onto the face.
            var moved = map(point + (before.Space == TextureSpace.World ? pose.DirectionToLocal(step) : step)) - place;
            moved = Space == TextureSpace.World ? newPose.DirectionToWorld(moved) : moved;
            return (Double3.Dot(moved, newRight), Double3.Dot(moved, newUp));
        }

        static float Size(double size)
        {
            return Math.Abs(size) < 1e-4 ? size < 0 ? -1e-4f : 1e-4f : (float)Math.Round(size, 6);
        }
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

    private (Double3 Right, Double3 Up, Double3 Out) Directions(Double3 normal)
    {
        var side = LevelAxes.Nearest(normal.ToVector3());
        Double3 up = side is LevelDirection.Up or LevelDirection.Down
            ? LevelDirection.North.ToVector()
            : LevelDirection.Up.ToVector();

        if (Align == TextureAlign.Axis)
        {
            return (Double3.Cross(up, side.ToVector()), up, side.ToVector());
        }

        // Lean "up" into the plane of the face by removing the part of it that sticks out.
        up = (up - normal * Double3.Dot(up, normal)).Normalized();
        return (Double3.Cross(up, normal), up, normal);
    }
}
