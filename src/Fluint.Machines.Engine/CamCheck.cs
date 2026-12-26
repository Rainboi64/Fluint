//
// CamCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Whether what rides on an outline can do so: it has to get there, and something has to bring it back when the outline goes away from it.</summary>
/// <remarks>It moves the two by themselves and not the machine, which may be running.</remarks>
internal static class CamCheck
{
    // So many places on the way of the outline are looked at.
    private const int Samples = 72;

    public static IEnumerable<MachineProblem> Look(MachinePlan plan)
    {
        foreach (var joint in plan.Joints)
        {
            if (joint is not { Cam: { } cam, Mechanism: { } mechanism })
            {
                continue;
            }

            var none = RigidMotion.None;
            if (cam.GapAt(none, none, none) is { } rest && rest < -1e-4 - cam.Bulge * 2)
            {
                yield return new MachineProblem("cam_inside", string.Create(CultureInfo.InvariantCulture,
                    $"{joint.PartName} is {-rest * 1000:0.#} mm inside {joint.OnName} at rest, so {joint.Name} pushes it out as soon as the machine runs. Move one of them."), [joint.Id])
                {
                    Part = joint.Joint.Part, Short = Says.That("cam_inside", "{0} is inside {1}.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), Reason = Says.That("cam_inside.why", "It reaches {0} into it, so it jumps out when the machine runs.", Says.Length(-rest))
                };
            }

            // With more joints in between, where the two can get to depends on the whole machine.
            if (cam.OfPart != 1 || cam.Ways.Length > 2)
            {
                continue;
            }

            var (own, other) = (cam.Ways[0], cam.Ways.Length > 1 ? cam.Ways[1] : null);
            var (nearest, least, most, reaches) = (double.PositiveInfinity, 0.0, 0.0, false);
            var (value, toward) = (0.0, 0);
            foreach (var at in PlacesOf(cam, other))
            {
                var on = other == null ? none : MotionOf(other, at);
                var (found, gap) = Reach(cam, own, on, value);
                nearest = Math.Min(nearest, Math.Abs(gap));
                if (found is not { } touches)
                {
                    continue;
                }

                (least, most) = reaches ? (Math.Min(least, touches), Math.Max(most, touches)) : (touches, touches);
                (value, reaches) = (touches, true);
                toward = toward != 0 ? toward : TowardOutline(cam, own, on, touches);
            }

            if (!reaches)
            {
                yield return new MachineProblem("cam_apart", string.Create(CultureInfo.InvariantCulture,
                    $"{joint.PartName} never gets to the outline of {joint.OnName}, whichever way both move{(double.IsFinite(nearest) ? $": it stays at least {nearest:0.###} m away" : "")}. Move one of them, or change the limits or the direction of {own.Joint.Name}."), [joint.Id])
                {
                    Part = joint.Joint.Part, Short = Says.That("cam_apart", "{0} never touches {1}.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)),
                    Reason = double.IsFinite(nearest) ? Says.That("cam_apart.why", "It stays at least {0} away.", Says.Length(nearest)) : Says.That("cam_apart.never", "It does not get there, whichever way both move.")
                };
                continue;
            }

            if (plan.Weighed.Contains(mechanism) && !Returns(plan, joint, cam, own, toward > 0 ? least : most, toward))
            {
                yield return new MachineProblem("cam_returns",
                    $"Nothing brings {joint.PartName} back to the outline of {joint.OnName}: {joint.Name} only pushes, and neither its weight nor a spring presses it there. Give {own.Joint.Name} a spring that pulls towards the outline all the way.", [joint.Id])
                {
                    Part = joint.Joint.Part, Short = Says.That("cam_returns", "Nothing brings {0} back to {1}.", LocalText.Called(joint.PartName), LocalText.Called(joint.OnName)), Reason = Says.That("cam_returns.why", "Neither its weight nor a spring presses it there.")
                };
            }
        }
    }

    private static IEnumerable<double> PlacesOf(CamRule cam, Way? way)
    {
        if (way == null)
        {
            return [0];
        }

        var reach = way.Slides ? cam.Size * 4 : Math.PI;
        var (least, most) = way.Joint.Limits is var (low, high) ? (Math.Max(low, -reach), Math.Min(high, reach)) : (-reach, reach);
        // From rest to both sides, so that each place is near the last one.
        return Enumerable.Range(0, Samples / 2 + 1).Select(i => most * i * 2 / Samples).Concat(Enumerable.Range(0, Samples / 2 + 1).Select(i => least * i * 2 / Samples));
    }

    private static RigidMotion MotionOf(Way way, double value)
    {
        return way.Slides ? RigidMotion.Along(way.Joint.Axis * (value * way.Sign)) : RigidMotion.About(way.Joint.Point, way.Joint.Axis, value * way.Sign);
    }

    // Where the part touches when the outline is there, or how far away it stays.
    private static (double? Value, double Gap) Reach(CamRule cam, Way way, RigidMotion on, double from)
    {
        const double enough = 1e-6, little = 1e-6;
        const int tries = 60;
        var (value, gap) = (from, double.PositiveInfinity);
        // A hinge moves what is far away from it farther.
        var farthest = way.Slides ? cam.Size : 0.2;
        for (var i = 0; i < tries; i++)
        {
            if (GapAt(value) is not { } now)
            {
                return (null, gap);
            }

            gap = now;
            if (Math.Abs(gap) <= enough)
            {
                return (value, gap);
            }

            if (GapAt(value + little) is not { } after || GapAt(value - little) is not { } before || Math.Abs(after - before) < 1e-4 * 2 * little)
            {
                return (null, gap);
            }

            var next = value - Math.Clamp(gap * 2 * little / (after - before), -farthest, farthest);
            next = way.Joint.Limits is var (low, high) ? Math.Clamp(next, low, high) : next;
            if (next == value)
            {
                return gap < 0 ? (value, gap) : (null, gap); // At its end.
            }

            value = next;
        }

        return (null, gap);

        double? GapAt(double at)
        {
            return cam.GapAt(MotionOf(way, at), on, RigidMotion.None);
        }
    }

    // Whether the part comes nearer to the outline when its number grows. Only where they touch, because from inside the nearest way out may be on the other side.
    private static int TowardOutline(CamRule cam, Way way, RigidMotion on, double touches)
    {
        const double little = 1e-6;
        return cam.GapAt(MotionOf(way, touches + little), on, RigidMotion.None) < cam.GapAt(MotionOf(way, touches - little), on, RigidMotion.None) ? 1 : -1;
    }

    // Whether the weight and the springs press the part against the outline also where it is farthest away.
    private static bool Returns(MachinePlan plan, PlannedJoint joint, CamRule cam, Way way, double far, int toward)
    {
        var mechanism = joint.Mechanism!;
        var own = plan.Joints.Find(one => one.Used == way.Joint)!;
        if (own.Strongest > 0 || own.Motor != null || mechanism.Rules.Any(rule => rule.Ways.Contains(way)) || mechanism.Cams.Any(other => other != cam && other.Ways.Contains(way)))
        {
            return true; // Something else works on it too, and only running it can say what that does.
        }

        var (weight, masses) = (0.0, plan.MassesOf(mechanism));
        foreach (var link in mechanism.Links.Where(link => link.Path.Contains(way)))
        {
            var mass = masses[link.Index];
            var pull = new Double3(0, -Mass.Gravity * mass.Kilograms, 0);
            weight += way.Sign * (way.Slides ? Double3.Dot(way.Joint.Axis, pull) : Double3.Dot(way.Joint.Axis, Double3.Cross(MotionOf(way, far).Moved(mass.Middle) - way.Joint.Point, pull)));
        }

        return toward * (weight + own.Stiffness * (own.Relaxed - far)) > 1e-6;
    }
}
