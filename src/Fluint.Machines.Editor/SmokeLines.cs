//
// SmokeLines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Numerics;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Editor;

/// <summary>A point of a line of smoke.</summary>
/// <param name="At">Where it is in the world.</param>
/// <param name="Turned">How much of its speed goes aside. 0 far away from everything.</param>
internal readonly record struct SmokePoint(Fluint.Layer.Mathematics.Vector3 At, float Turned);

/// <summary>
///     How smoke would go around something that moves. The air itself is not calculated, so this is an estimate from the pushes that are: whoever is carried by the air sends
///     it down, and whoever is held back by it pushes it aside.
/// </summary>
/// <remarks>
///     Each place with a push across the air has a swirl of the strength that belongs to that push (Kutta and Joukowski: push = thickness of the air x speed x swirl x width),
///     which goes on behind both of its ends, as behind the ends of a wing. Each place with a push along the air sends out as much as belongs to that (drag / (thickness x
///     speed)), which is what the calm air behind it does from far away. Where air tears off there are swirls in reality, and here there are none.
/// </remarks>
internal sealed class SmokeLines
{
    public const int Points = 44;

    private const int Beside = 9, Around = 8;

    // More would take longer than a picture may. The strongest are enough.
    private const int MostPlaces = 48;

    // What goes past so much faster or slower than the rest, in parts of that, turns by itself. The blades of a propeller are left out.
    private const float SameWay = 0.6f;

    private readonly List<Swirl> _swirls = [];

    /// <summary>One after the other, each with <see cref="Points" /> points.</summary>
    public List<SmokePoint> All { get; } = [];

    /// <summary>How fast the air goes past, in metres per second.</summary>
    public float Speed { get; private set; }

    /// <summary>How far a line goes, in metres.</summary>
    public float Length { get; private set; }

    private readonly record struct Swirl(Vector3 From, Vector3 To, Vector3 Way, float Strength, float Source, float Core);

    /// <param name="touches">All of one thing.</param>
    /// <param name="density">Of the air, in kilograms per cubic metre.</param>
    public void Make(ReadOnlySpan<AirTouch> touches, float density)
    {
        All.Clear();
        _swirls.Clear();
        var (mean, area) = (Vector3.Zero, 0f);
        foreach (ref readonly var touch in touches)
        {
            var size = SizeOf(touch);
            mean += ToNumerics(touch.Flow) * size;
            area += size;
        }

        mean = area > 0 ? mean / area : mean;
        Speed = mean.Length();
        if (Speed < 0.2f)
        {
            return;
        }

        var along = mean / Speed;
        var lift = Vector3.Zero;
        foreach (ref readonly var touch in touches)
        {
            if (Goes(touch, mean))
            {
                var push = ToNumerics(touch.Push);
                lift += push - along * Vector3.Dot(push, along);
            }
        }

        // Where it is carried to, or straight up when it is not.
        var up = lift.Length() > 1e-6f ? Vector3.Normalize(lift) : Across(along);
        var side = Vector3.Cross(along, up);
        var (least, most) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (ref readonly var touch in touches)
        {
            if (!Goes(touch, mean))
            {
                continue;
            }

            Add(touch, along, density);
            var (at, a, b) = (ToNumerics(touch.At), ToNumerics(touch.Along), ToNumerics(touch.Across));
            var middle = new Vector3(Vector3.Dot(at, along), Vector3.Dot(at, up), Vector3.Dot(at, side));
            var half = new Vector3(Reach(a, b, along), Reach(a, b, up), Reach(a, b, side));
            (least, most) = (Vector3.Min(least, middle - half), Vector3.Max(most, middle + half));
        }

        if (_swirls.Count == 0)
        {
            return;
        }

        if (_swirls.Count > MostPlaces)
        {
            _swirls.Sort((a, b) => (b.Source + Math.Abs(b.Strength)).CompareTo(a.Source + Math.Abs(a.Strength)));
            _swirls.RemoveRange(MostPlaces, _swirls.Count - MostPlaces);
        }

        var extent = most - least;
        var large = Math.Max(extent.X, Math.Max(extent.Y, extent.Z));
        var gap = large * 0.05f;
        var begin = least.X - large * 0.4f;
        Length = extent.X + large * 2.4f;
        for (var i = 0; i < Beside; i++)
        {
            var z = float.Lerp(least.Z, most.Z, (i + 0.5f) / Beside);
            // Along what is there and not along the box around it: wings can go up to the outside.
            var (low, high) = HeightsAt(touches, mean, up, side, z, extent.Z / Beside, least.Y, most.Y);
            Follow(PointAt(begin, high + gap, z), along);
            Follow(PointAt(begin, low - gap, z), along);
        }

        // A bundle around each end, where the air goes from below to above.
        foreach (var end in (ReadOnlySpan<float>)[least.Z, most.Z])
        {
            var (low, high) = HeightsAt(touches, mean, up, side, end, extent.Z / Beside, least.Y, most.Y);
            for (var i = 0; i < Around; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * (i + 0.5f) / Around);
                var far = gap * (i % 2 == 0 ? 1.1f : 2);
                Follow(PointAt(begin, (low + high) / 2 + far * sin, end + far * cos), along);
            }
        }

        return;

        Vector3 PointAt(float x, float y, float z)
        {
            return along * x + up * y + side * z;
        }
    }

    private static (float Low, float High) HeightsAt(ReadOnlySpan<AirTouch> touches, Vector3 mean, Vector3 up, Vector3 side, float z, float near, float least, float most)
    {
        var (low, high) = (float.MaxValue, float.MinValue);
        foreach (ref readonly var touch in touches)
        {
            var (at, a, b) = (ToNumerics(touch.At), ToNumerics(touch.Along), ToNumerics(touch.Across));
            if (Goes(touch, mean) && Math.Abs(Vector3.Dot(at, side) - z) <= Reach(a, b, side) + near / 2)
            {
                var (y, half) = (Vector3.Dot(at, up), Reach(a, b, up));
                (low, high) = (Math.Min(low, y - half), Math.Max(high, y + half));
            }
        }

        return low > high ? (least, most) : (low, high);
    }

    private void Add(in AirTouch touch, Vector3 along, float density)
    {
        var push = ToNumerics(touch.Push);
        var back = Vector3.Dot(push, along);
        var carried = push - along * back;
        var strong = carried.Length();
        var (at, a, b) = (ToNumerics(touch.At), ToNumerics(touch.Along), ToNumerics(touch.Across));
        var way = strong > 1e-9f ? Vector3.Cross(carried / strong, along) : Vector3.Zero;
        var half = Reach(a, b, way);
        var core = 0.5f * Math.Max(1e-3f, MathF.Sqrt(SizeOf(touch)));
        var source = Math.Max(0, back) / (density * Speed) / (4 * MathF.PI);
        var strength = half > 1e-6f ? strong / (density * Speed * 2 * half) / (4 * MathF.PI) : 0;
        if (source > 0 || strength > 0)
        {
            _swirls.Add(new Swirl(at - way * half, at + way * half, way, strength, source, core * core));
        }
    }

    private void Follow(Vector3 at, Vector3 along)
    {
        var (time, before) = (Length / Speed / (Points - 1), along * Speed);
        for (var i = 0; i < Points; i++)
        {
            var now = SpeedAt(at, along);
            All.Add(new SmokePoint(new Fluint.Layer.Mathematics.Vector3(at.X, at.Y, at.Z), (now - along * Vector3.Dot(now, along)).Length() / Speed));
            // By this speed and the last one, which costs only one look for each point.
            at += (now * 1.5f - before * 0.5f) * time;
            before = now;
        }
    }

    /// <summary>How fast the smoke goes somewhere.</summary>
    private Vector3 SpeedAt(Vector3 at, Vector3 along)
    {
        var sum = Vector3.Zero;
        foreach (var one in _swirls)
        {
            var (from, to) = (at - one.From, at - one.To);
            if (one.Strength > 0)
            {
                // Along the place itself, and then away with the air from both of its ends.
                var (nearFrom, nearTo) = (Vector3.Dot(from, one.Way), Vector3.Dot(to, one.Way));
                var aside = from - one.Way * nearFrom;
                sum += Vector3.Cross(one.Way, aside) * (one.Strength * (nearFrom / from.Length() - nearTo / to.Length()) / (aside.LengthSquared() + one.Core));
                sum += Behind(to, along, one) - Behind(from, along, one);
            }

            var middle = (from + to) / 2;
            var far = middle.LengthSquared() + one.Core;
            sum += middle * (one.Source / (far * MathF.Sqrt(far)));
        }

        // Never thrown back: what is close to a strong place would go in circles.
        var most = Speed * 0.9f;
        var length = sum.Length();
        return along * Speed + (length > most ? sum * (most / length) : sum);
    }

    private static Vector3 Behind(Vector3 from, Vector3 along, in Swirl one)
    {
        var far = Vector3.Dot(from, along);
        var aside = from - along * far;
        return Vector3.Cross(along, aside) * (one.Strength * (1 + far / MathF.Sqrt(from.LengthSquared() + one.Core)) / (aside.LengthSquared() + one.Core));
    }

    private static bool Goes(in AirTouch touch, Vector3 mean)
    {
        return (ToNumerics(touch.Flow) - mean).Length() < SameWay * mean.Length();
    }

    private static float SizeOf(in AirTouch touch)
    {
        return 4 * Vector3.Cross(ToNumerics(touch.Along), ToNumerics(touch.Across)).Length();
    }

    private static float Reach(Vector3 a, Vector3 b, Vector3 way)
    {
        return Math.Abs(Vector3.Dot(a, way)) + Math.Abs(Vector3.Dot(b, way));
    }

    // Straight up as far as that is across, and to a side for what falls straight down.
    private static Vector3 Across(Vector3 along)
    {
        var up = Math.Abs(along.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY;
        return Vector3.Normalize(up - along * Vector3.Dot(up, along));
    }

    private static Vector3 ToNumerics(Fluint.Layer.Levels.Geometry.Double3 from)
    {
        return new Vector3((float)from.X, (float)from.Y, (float)from.Z);
    }
}
