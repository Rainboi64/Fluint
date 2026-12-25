//
// ILevelHand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Machines;

/// <summary>
///     A hand in a level that runs. It takes anything that moves by one point, pulls it while time goes on, and throws it: loose things, parts on joints, and what scripts
///     have let fall. It never stops the time and never changes the level.
/// </summary>
/// <remarks>
///     <para>
///         What a hand does is in <see cref="LevelMotion.Hand" /> and <see cref="LevelMotion.Throws" />, and each <see cref="IMover" /> does it for what it moves. So there is
///         one hand for everything, and it holds on when a module is replaced. <see cref="HandFeel" /> has its numbers.
///     </para>
///     <para>To put a machine exactly somewhere while time stands still, use <see cref="IMachines.Drive" /> and <see cref="IMachines.Drag" />.</para>
/// </remarks>
/// <example>
///     <code>
///         hand.Fling(document, document.Motion.MoverOf(crate)!.Value, corner, new Vector3(5, 3, 0));   // Off its middle, so it spins too.
///     </code>
/// </example>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelHand : IModule
{
    /// <summary>Holds something by one point and pulls it to a place while time goes on. Call it again to pull it elsewhere. What was held before is let go.</summary>
    /// <param name="document">The level. It has to be running, or nothing is held.</param>
    /// <param name="what">What to hold. See <see cref="LevelMotion.MoverOf(Ecs.Entity)" />.</param>
    /// <param name="point">Where it is held, in the world as it is shown now. Only counts when it was not held before.</param>
    /// <param name="target">Where that point should go.</param>
    /// <returns>False when it is not there, or is none that a hand can move.</returns>
    bool Hold(LevelDocument document, MotionId what, Vector3 point, Vector3 target);

    /// <summary>Lets go of what is held.</summary>
    /// <param name="document">The level.</param>
    /// <param name="speed">With which speed the held point leaves, in metres per second: that of the hand. Null lets it go on as it moves now.</param>
    void LetGo(LevelDocument document, Vector3? speed = null);

    /// <summary>
    ///     Throws something: a point of it gets this speed at once, or what comes nearest to that where joints hold it. When the point is not in its middle it spins too. While
    ///     time stands still this waits until it goes on.
    /// </summary>
    /// <param name="document">The level. It has to be running.</param>
    /// <param name="what">As for <see cref="Hold" />.</param>
    /// <param name="point">Where, in the world as it is shown now.</param>
    /// <param name="speed">In metres per second, not more than <see cref="HandFeel.Fastest" />.</param>
    /// <returns>As <see cref="Hold" />.</returns>
    bool Fling(LevelDocument document, MotionId what, Vector3 point, Vector3 speed);
}
