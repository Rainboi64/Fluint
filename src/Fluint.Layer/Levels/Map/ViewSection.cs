//
// ViewSection.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     The plane at which a view cuts the level, so that one sees inside. What is in front of it is gone from the picture and from clicks. The
///     level itself knows nothing about it.
/// </summary>
/// <param name="Normal">The direction from the plane to what is cut away, with length 1.</param>
/// <param name="Distance">How far the plane is from the zero point in that direction, in metres.</param>
public readonly record struct ViewSection(Vector3 Normal, float Distance)
{
    /// <summary>
    ///     What is as close to the plane as this, in metres, counts as cut away. So a block that ends exactly there, as blocks on a grid do, has a cut
    ///     face like all others, and one that begins there leaves nothing behind.
    /// </summary>
    public const float Slack = 0.0005f;

    /// <summary>The world axis it is across, or null when it stands askew.</summary>
    public LevelAxis? Axis
    {
        get
        {
            for (var axis = 0; axis < 3; axis++)
            {
                if (Math.Abs(Normal[axis]) > 0.99999f)
                {
                    return (LevelAxis)axis;
                }
            }

            return null;
        }
    }

    /// <summary>Where it is, as people say it: the coordinate on its axis, or how far it is from the zero point when it stands askew.</summary>
    public float Position => Axis is { } axis ? Distance * MathF.Sign(Normal[(int)axis]) : Distance;

    /// <summary>The same plane with the other side cut away.</summary>
    public ViewSection Flipped => new(-Normal, -Distance);

    /// <summary>The plane through a point.</summary>
    /// <param name="point">Any point on it.</param>
    /// <param name="normal">Where to what is cut away. It can have any length.</param>
    public static ViewSection Through(Vector3 point, Vector3 normal)
    {
        // Without tiny parts of other axes, so that a plane along an axis is exactly along it.
        normal = Vector3.Normalize(normal);
        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(normal[axis]) > 0.99999f)
            {
                var sign = MathF.Sign(normal[axis]);
                normal = Vector3.Zero;
                normal[axis] = sign;
            }
        }

        return new ViewSection(normal, Vector3.Dot(point, normal));
    }

    /// <summary>The same plane at another <see cref="Position" />.</summary>
    public ViewSection At(float position)
    {
        return this with { Distance = Axis is { } axis ? position * MathF.Sign(Normal[(int)axis]) : position };
    }

    /// <summary>How far a point is on the side that is cut away, in metres. Negative on the other side.</summary>
    public float To(Vector3 point)
    {
        return Vector3.Dot(point, Normal) - Distance;
    }

    public bool CutsAway(Vector3 point)
    {
        return To(point) >= -Slack;
    }

    /// <summary>Whether nothing of a box is left.</summary>
    public bool CutsAway(LevelBounds box)
    {
        return To(box.Center) - Reach(box) >= -Slack;
    }

    /// <summary>Whether a box is on both sides.</summary>
    public bool Cuts(LevelBounds box)
    {
        var (middle, reach) = (To(box.Center), Reach(box));
        return middle - reach < -Slack && middle + reach >= -Slack;
    }

    /// <summary>Leaves of a line what is not cut away. False when that is nothing.</summary>
    public bool Clip(ref Vector3 from, ref Vector3 to)
    {
        var (a, b) = (To(from), To(to));
        if (a >= -Slack && b >= -Slack)
        {
            return false;
        }

        if (a >= -Slack)
        {
            from = Vector3.Lerp(to, from, Math.Min(b / (b - a), 1));
        }
        else if (b >= -Slack)
        {
            to = Vector3.Lerp(from, to, Math.Min(a / (a - b), 1));
        }

        return true;
    }

    /// <summary>
    ///     The part of a ray that is not cut away: where it begins, and how far it goes from there. False when all of it is.
    /// </summary>
    /// <param name="ray">Begins at the plane afterwards when it came from the side that is cut away.</param>
    /// <param name="reach">Infinite when it does not end.</param>
    /// <param name="isThrough">Whether it came through the plane, so that it can begin in the middle of something solid.</param>
    public bool Clip(ref MapRay ray, out float reach, out bool isThrough)
    {
        var (before, towards) = (To(ray.Origin), Vector3.Dot(ray.Direction, Normal));
        (reach, isThrough) = (float.PositiveInfinity, false);
        if (before < 0)
        {
            reach = towards > 1e-9f ? -before / towards : float.PositiveInfinity;
            return true;
        }

        if (towards > -1e-9f)
        {
            return false;
        }

        ray = ray with { Origin = ray.At(-before / towards) };
        isThrough = true;
        return true;
    }

    /// <summary>Two directions in the plane that are at right angles to each other. For a plane along an axis they are the other two.</summary>
    public (Vector3 Across, Vector3 Along) Directions()
    {
        var across = Math.Abs(Normal.Y) > 0.99f ? Vector3.UnitX : Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Normal));
        return (across, Vector3.Cross(Normal, across));
    }

    /// <summary>Four numbers, for <see cref="TryParse" />.</summary>
    public override string ToString()
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Normal.X} {Normal.Y} {Normal.Z} {Distance}");
    }

    public static bool TryParse(string? text, out ViewSection section)
    {
        section = default;
        var numbers = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => float.TryParse(part, CultureInfo.InvariantCulture, out var number) ? number : float.NaN).ToArray();
        if (numbers.Length != 4 || !numbers.All(float.IsFinite) || new Vector3(numbers[0], numbers[1], numbers[2]) is var normal && normal.Length() < 0.5f)
        {
            return false;
        }

        section = Math.Abs(normal.Length() - 1) < 1e-5f ? new ViewSection(normal, numbers[3]) : new ViewSection(Vector3.Normalize(normal), numbers[3]);
        return true;
    }

    private float Reach(LevelBounds box)
    {
        var half = box.Size * 0.5f;
        return Math.Abs(Normal.X) * half.X + Math.Abs(Normal.Y) * half.Y + Math.Abs(Normal.Z) * half.Z;
    }
}
