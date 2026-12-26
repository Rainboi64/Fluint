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
    [ScriptBox("push", "Pushes something loose, and of a group or a copy each piece. What is not loose stays where it is. Several pushes add up.", Acts = true)]
    public static void Push(IScript script, ScriptBlock block, [Value("Where to: it is pushed to where this place looks. \"look-at\" and \"turn\" make such a place.")] Pose along,
        [Value("How much faster it gets, whatever it weighs.", Min = 0, Max = 1000, Unit = "m/s")] double strength = 5,
        [Value("How many turns in a second it tumbles forward then.", Min = -100, Max = 100)] double tumble = 0)
    {
        var ahead = along.DirectionToWorld(new Double3(0, 0, -1));
        var right = along.DirectionToWorld(new Double3(1, 0, 0));
        script.Change.Push(block, (ahead * strength).ToVector3(), (right * (-2 * Math.PI * tumble)).ToVector3());
    }
}
