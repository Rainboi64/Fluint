//
// AirTouch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>What the air does at one place of something that moves, in the world. All of them together are what moves it.</summary>
/// <param name="Of">What moves as one: something loose, or a machine by one of its parts.</param>
/// <param name="At">The middle of the place.</param>
/// <param name="Normal">Where its face looks, with length 1.</param>
/// <param name="Along">From the middle to one edge of it.</param>
/// <param name="Across">From the middle to the edge beside that one.</param>
/// <param name="Push">What the air pushes here, in newtons.</param>
/// <param name="Flow">How the air goes past, in metres per second: the wind, without how fast the place itself goes.</param>
public readonly record struct AirTouch(MotionId Of, Double3 At, Double3 Normal, Double3 Along, Double3 Across, Double3 Push, Double3 Flow);

/// <summary>What the views of the map editor show of the air while a level runs. Each can be on or off by itself.</summary>
[Flags]
public enum AirMarks
{
    None = 0,

    /// <summary>An arrow at each place where the air pushes.</summary>
    Arrows = 1,

    /// <summary>The faces are tinted by how hard it pushes or pulls on them.</summary>
    Colours = 2,

    /// <summary>Lines of smoke that go past. They are an estimate from the pushes, because the air itself is not calculated.</summary>
    Smoke = 4
}
