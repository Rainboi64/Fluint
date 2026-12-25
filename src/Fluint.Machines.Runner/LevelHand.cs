//
// LevelHand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Runner;

/// <summary>Writes what the hand does into the <see cref="LevelMotion" />. The movers do the rest.</summary>
public sealed class LevelHand(ILevelRunner runner) : ILevelHand
{
    public bool Hold(LevelDocument document, MotionId what, Vector3 point, Vector3 target)
    {
        ArgumentNullException.ThrowIfNull(document);
        runner.Update(document);
        var motion = document.Motion;
        if (motion.WayOf(what) is not { } way)
        {
            if (motion.Hand?.What == what)
            {
                motion.Hold(null);
            }

            return false;
        }

        motion.Hold(new MotionHand(what, motion.Hand is { } before && before.What == what ? before.AtRest : way.Back(point), target));
        return true;
    }

    public void LetGo(LevelDocument document, Vector3? speed = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var motion = document.Motion;
        if (motion.Hand is not { } hand)
        {
            return;
        }

        motion.Hold(null);
        if (speed is { } given)
        {
            motion.Add(new Throw(hand.What, hand.AtRest, Limited(given)));
        }
    }

    public bool Fling(LevelDocument document, MotionId what, Vector3 point, Vector3 speed)
    {
        ArgumentNullException.ThrowIfNull(document);
        runner.Update(document);
        if (document.Motion.WayOf(what) is not { } way)
        {
            return false;
        }

        document.Motion.Add(new Throw(what, way.Back(point), Limited(speed)));
        return true;
    }

    private static Double3 Limited(Double3 speed)
    {
        var length = speed.Length;
        return !double.IsFinite(length) ? Double3.Zero : length > HandFeel.Fastest ? speed * (HandFeel.Fastest / length) : speed;
    }
}
