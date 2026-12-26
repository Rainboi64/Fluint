//
// IAirflow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>Knows what air does to something by its shape. Whoever moves things asks it, so that a loose thing and a part of a machine with the same shape feel the same.</summary>
/// <remarks>
///     The air itself is not calculated. Every outer face feels it by how fast it moves against it, at which angle and how large it is, and that is all: there are no swirls, and nothing
///     disturbs the air for anything else, except that a block shelters what is close behind it in the same thing.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IAirflow : IModule
{
    /// <summary>Looks at the outside of something once, for as long as it keeps its form.</summary>
    /// <param name="pieces">All that moves together, where it is at rest.</param>
    IAirShape ShapeOf(IReadOnlyList<LevelPiece> pieces);
}

/// <summary>The outside of something that moves in one piece, as the air sees it.</summary>
public interface IAirShape
{
    /// <summary>In how many places it is looked at. 0 when it has no outside.</summary>
    int Places { get; }

    /// <summary>What the air does to it.</summary>
    /// <param name="flow">The air at this moment.</param>
    /// <param name="motion">From where the pieces were to where they are.</param>
    /// <param name="about">A point in the world.</param>
    /// <param name="speed">How fast the thing moves at that point, in metres per second.</param>
    /// <param name="turning">How it turns, in radians per second.</param>
    /// <remarks>In still air it never does anything but take energy: every place is pushed against the way that it goes itself.</remarks>
    AirPush PushOn(in AirFlow flow, in RigidMotion motion, Double3 about, Double3 speed, Double3 turning);

    /// <summary>The same place by place, for whoever shows it. The sum of these is <see cref="PushOn" />.</summary>
    /// <param name="flow">The air at this moment.</param>
    /// <param name="motion">From where the pieces were to where they are.</param>
    /// <param name="about">A point in the world.</param>
    /// <param name="speed">How fast the thing moves at that point, in metres per second.</param>
    /// <param name="turning">How it turns, in radians per second.</param>
    /// <param name="what">What moves, for <see cref="AirTouch.Of" />.</param>
    /// <param name="touches">They are added here.</param>
    void TouchesOn(in AirFlow flow, in RigidMotion motion, Double3 about, Double3 speed, Double3 turning, MotionId what, ICollection<AirTouch> touches);

    /// <summary>How strongly that depends on the speed. Rather too much than too little.</summary>
    AirHold HoldOn(in AirFlow flow, in RigidMotion motion, Double3 about, Double3 speed, Double3 turning);
}
