//
// AirShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Air;

/// <summary>Faces that look nearly the same way and lie beside each other. Together they are what the air sees as one plate, or one side of something thick.</summary>
/// <param name="U">Along one side of the rectangle around it.</param>
/// <param name="V">Along the other.</param>
/// <param name="Width">How long it is along <see cref="U" />.</param>
/// <param name="Height">How long it is along <see cref="V" />.</param>
/// <param name="Area">In square metres, with what is covered.</param>
/// <param name="Thickness">How thick the thing is behind it.</param>
/// <param name="Roundness">0 when it is a side of its own, and 1 when it is only a small part of something round.</param>
/// <param name="IsHollow">Whether that is round inwards, like a bowl.</param>
/// <param name="InFront">For something round: how much of its whole surface moves into the air, for each of <see cref="Directions" />.</param>
internal sealed record Sheet(Double3 U, Double3 V, double Width, double Height, double Area, double Thickness, double Roundness, bool IsHollow, float[]? InFront)
{
    public readonly double Straight = PressureRule.Straight(Math.Max(Width, Height) / Math.Min(Width, Height));

    public readonly double Front = PressureRule.FrontOf(PressureRule.Straight(Math.Max(Width, Height) / Math.Min(Width, Height)));

    public readonly double Behind = PressureRule.Behind(Thickness / (Area / Math.Max(Width, Height)));
}

/// <summary>A place on a <see cref="Sheet" /> where the air is looked at.</summary>
/// <param name="Sheet">Its number.</param>
/// <param name="At">Its middle, where the thing is at rest.</param>
/// <param name="Normal">Where it looks. It can be a little different from its neighbours, as in a plate that is bent.</param>
/// <param name="Lies">Where the middle between this side and the other one looks. A thin thing feels the air by how that lies, and not by how its two sides lean to each other.</param>
/// <param name="Bent">For a place in something that is bent: how all of it lies for air that follows it from each of the four sides, as in <paramref name="First" />. Null in something straight.</param>
/// <param name="Area">Without what is covered.</param>
/// <param name="First">How much more than evenly the push works here when the air comes from the end of <see cref="Sheet.U" />, its beginning, the end of <see cref="Sheet.V" /> and its beginning.</param>
/// <param name="Open">For each of <see cref="Directions" /> how free the way there is, or null when nothing is near.</param>
/// <param name="Along">From its middle to its edge along <see cref="Sheet.U" />, only to show it.</param>
/// <param name="Across">The same along <see cref="Sheet.V" />.</param>
internal readonly record struct Place(int Sheet, Double3 At, Double3 Normal, Double3 Lies, Double3[]? Bent, double Area, (double EndU, double BeginU, double EndV, double BeginV) First, float[]? Open, Double3 Along, Double3 Across);

/// <inheritdoc cref="IAirShape" />
internal sealed class AirShape(Sheet[] sheets, Place[] places) : IAirShape
{
    // In m/s. Slower than this nothing is felt.
    private const double Still = 1e-9;

    public int Places => places.Length;

    public ReadOnlySpan<Sheet> Sheets => sheets;

    public ReadOnlySpan<Place> All => places;

    public AirPush PushOn(in AirFlow flow, in RigidMotion motion, Double3 about, Double3 speed, Double3 turning)
    {
        // Everything as the thing itself sees it, so that nothing of it has to be moved.
        var back = new RigidMotion(-motion.X, -motion.Y, -motion.Z, motion.W, Double3.Zero);
        var (center, own, turn) = (motion.Back(about), back.Turned(speed - flow.Wind), back.Turned(turning));
        var (force, torque) = (Double3.Zero, Double3.Zero);
        foreach (ref readonly var place in places.AsSpan())
        {
            var arm = place.At - center;
            var push = PushAt(place, own + Double3.Cross(turn, arm));
            force += push;
            torque += Double3.Cross(arm, push);
        }

        return new AirPush(motion.Turned(force * flow.Density), motion.Turned(torque * flow.Density));
    }

    public void TouchesOn(in AirFlow flow, in RigidMotion motion, Double3 about, Double3 speed, Double3 turning, MotionId what, ICollection<AirTouch> touches)
    {
        var back = new RigidMotion(-motion.X, -motion.Y, -motion.Z, motion.W, Double3.Zero);
        var (center, own, turn) = (motion.Back(about), back.Turned(speed - flow.Wind), back.Turned(turning));
        foreach (ref readonly var place in places.AsSpan())
        {
            var goes = own + Double3.Cross(turn, place.At - center);
            touches.Add(new AirTouch(what, motion.Moved(place.At), motion.Turned(place.Normal), motion.Turned(place.Along), motion.Turned(place.Across), motion.Turned(PushAt(place, goes) * flow.Density), motion.Turned(-goes)));
        }
    }

    public AirHold HoldOn(in AirFlow flow, in RigidMotion motion, Double3 about, Double3 speed, Double3 turning)
    {
        var back = new RigidMotion(-motion.X, -motion.Y, -motion.Z, motion.W, Double3.Zero);
        var (center, own, turn) = (motion.Back(about), back.Turned(speed - flow.Wind), back.Turned(turning));
        var (going, turns) = (new Inertia(), new Inertia());
        foreach (ref readonly var place in places.AsSpan())
        {
            var arm = place.At - center;
            var (sheet, first) = (sheets[place.Sheet], place.First);
            var fast = (own + Double3.Cross(turn, arm)).Length;
            // At most as steep as an endless plate at a small angle, and never less than one that is hit straight.
            var steep = 2 + (1 - sheet.Roundness) * PressureRule.IsThin(sheet.Thickness / Math.Max(sheet.Width, sheet.Height))
                * PressureRule.SlopeOf(Math.Max(sheet.Width, sheet.Height) / Math.Min(sheet.Width, sheet.Height)) * 0.6 * Math.Max(Math.Max(first.EndU, first.BeginU), Math.Max(first.EndV, first.BeginV));
            var hold = 0.5 * flow.Density * place.Area * fast * steep;
            going += Dyad(place.Normal, hold);
            turns += Dyad(Double3.Cross(arm, place.Normal), hold);
        }

        return new AirHold(going.Turned(motion), turns.Turned(motion));

        static Inertia Dyad(Double3 way, double factor)
        {
            return new Inertia(way.X * way.X * factor, way.Y * way.Y * factor, way.Z * way.Z * factor, way.X * way.Y * factor, way.Y * way.Z * factor, way.Z * way.X * factor);
        }
    }

    // For air with a thickness of 1.
    private Double3 PushAt(in Place place, Double3 speed)
    {
        var fast = speed.Length;
        if (!(fast > Still))
        {
            return Double3.Zero;
        }

        var (sheet, normal, way) = (sheets[place.Sheet], place.Normal, speed / fast);
        var into = Double3.Dot(way, normal);
        var (thin, push) = (0.0, Double3.Zero);
        var flat = 1 - sheet.Roundness;
        if (flat > 0)
        {
            var (u, v) = (Double3.Dot(way, sheet.U), Double3.Dot(way, sheet.V));
            var (alongU, alongV) = (u * u, v * v);
            var along = alongU + alongV;
            (alongU, alongV) = along > 1e-12 ? (alongU / along, alongV / along) : (0.5, 0.5);
            var across = alongU * sheet.Height * sheet.Height + alongV * sheet.Width * sheet.Width;
            var thickness = sheet.Thickness * Math.Sqrt(across) / sheet.Area;
            thin = PressureRule.IsThin(thickness);
            if (thin > 0)
            {
                var plate = place.Lies;
                var lies = Double3.Dot(way, plate);
                if (place.Bent is { } bent)
                {
                    var whole = bent[u > 0 ? 0 : 1] * alongU + bent[v > 0 ? 2 : 3] * alongV;
                    plate = (plate + (whole - plate) * PressureRule.Follows(Math.Abs(lies))).Normalized();
                    lies = Double3.Dot(way, plate);
                }

                var s = Math.Min(1, Math.Abs(lies));
                var share = lies > 0 ? sheet.Front : sheet.Straight - sheet.Front;
                // Air that follows a plate pushes mostly near the edge that it meets first.
                var first = alongU * (u > 0 ? place.First.EndU : place.First.BeginU) + alongV * (v > 0 ? place.First.EndV : place.First.BeginV);
                push += plate * (-Math.Sign(lies) * OpenTo(place, lies > 0, way) * flat * thin * share * PressureRule.Thin(s, across / sheet.Area, thickness, sheet.Straight) * (1 + (first - 1) * PressureRule.Follows(s)));
            }
        }

        var open = OpenTo(place, into > 0, way);
        if (thin < 1 || sheet.Roundness > 0)
        {
            var s = Math.Min(1, Math.Abs(into));
            var pressure = flat * (1 - thin) * PressureRule.Thick(s) * (into > 0 ? sheet.Front : (sheet.Straight - sheet.Front) * sheet.Behind);
            if (sheet.Roundness > 0)
            {
                pressure += sheet.Roundness * PressureRule.Round(s, into > 0, sheet.IsHollow, Directions.At(sheet.InFront!, way));
            }

            push += normal * (-Math.Sign(into) * open * pressure);
        }

        // All of it is against the way that the place itself goes, so that still air can only take energy.
        return (push - (way - normal * into) * (open * PressureRule.Rubbing)) * (0.5 * fast * fast * place.Area);
    }

    // What shelters it is before it when it moves into the air, and behind it otherwise.
    private static double OpenTo(in Place place, bool isInFront, Double3 way)
    {
        return place.Open == null ? 1 : Directions.At(place.Open, isInFront ? way : -way);
    }
}
