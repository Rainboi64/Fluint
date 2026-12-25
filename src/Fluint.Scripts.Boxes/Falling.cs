//
// Falling.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Boxes for what is loose while the level plays: it falls, collides and is pushed.</summary>
public sealed class Falling : IScriptBoxes
{
    [ScriptBox("set-loose", "Lets something fall and collide from now on, or takes hold of it, so that it stays where it is and can be moved again. A script cannot move what is loose, only push it.", Acts = true)]
    public static void SetLoose(IScript script, ScriptBlock block, [Value("Whether it is loose. Off takes hold of it.")] bool loose = true,
        [Value("Whether each piece of a group or a copy falls for itself. Otherwise all of it is one piece.")] bool apart = false)
    {
        script.Change.SetLoose(block, loose, apart);
    }

    [ScriptBox("push", "Pushes something loose, and of a group or a copy each piece. What is not loose stays where it is. Several pushes add up.", Acts = true)]
    public static void Push(IScript script, ScriptBlock block, [Value("Where to: it is pushed to where this place looks. \"look-at\" and \"turn\" make such a place.")] Pose along,
        [Value("How much faster it gets, whatever it weighs.", Min = 0, Max = 1000, Unit = "m/s")] double strength = 5,
        [Value("How many turns in a second it tumbles forward then.", Min = -100, Max = 100)] double tumble = 0)
    {
        var ahead = along.DirectionToWorld(new Double3(0, 0, -1));
        var right = along.DirectionToWorld(new Double3(1, 0, 0));
        script.Change.Push(block, (ahead * strength).ToVector3(), (right * (-2 * Math.PI * tumble)).ToVector3());
    }

    [ScriptBox("speed-of", "How something loose moves now. What a script moves has no speed here, and what a joint moves only that of its middle.")]
    public static (double Speed, Pose Along, double Turning, bool Loose, bool Rests) SpeedOf(IScript script, ScriptBlock block)
    {
        if (script.Find(block) is not { } found)
        {
            return (0, Pose.Identity, 0, false, false);
        }

        double speed = found.Speed.Length();
        return (speed, Places.LookAt(found.Place, Pose.At(found.Pose.Position + found.Speed)), found.Turning.Length() / (2 * Math.PI), found.FallsWith != null, found.IsAsleep);
    }
}
