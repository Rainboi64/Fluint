//
// ILevelRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Threading;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>
///     Lets a level run: the one Play, Pause and Stop for everything in it that moves, machines (<see cref="IMachines" />) and loose things
///     (<see cref="ILooseThings" />). Works without a window. Nothing here ever changes the level: what moves is in <see cref="LevelDocument.Motion" />.
/// </summary>
/// <remarks>
///     <para>
///         Time goes in steps of <see cref="LevelMotion.TimeStep" />. In each, first the joints move their parts, and then the loose things meet them; where a machine feels its weight, both move together. The
///         same run always gives the same result on the same computer, no matter how fast it was played.
///     </para>
///     <para>
///         When somebody changes the level while it runs, everything that stands still and the speed of a motor count at once. A change to something that
///         moves puts everything back and stays, with a <see cref="LevelMotion.Message" />.
///     </para>
/// </remarks>
/// <example>
///     <code>
///         runner.RunTo(document, 10);                                  // Ten seconds, as fast as the computer can.
///         var place = document.Motion.PoseOf(ball, document.PoseOf(ball));
///         runner.Stop(document);                                       // Everything is back in its place.
///     </code>
/// </example>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelRunner : IModule
{
    /// <summary>Lets time go on. Someone has to call <see cref="Follow" /> then.</summary>
    /// <exception cref="LevelEditException">There is nothing that could move, not even by hand, or a machine cannot. The message says what the reason is.</exception>
    void Play(LevelDocument document);

    /// <summary>Lets time stand still. The parts stay where they are.</summary>
    void Pause(LevelDocument document);

    /// <summary>Puts everything back to where it is in the level, and forgets speeds that were set with <see cref="IMachines.SetSpeed" />.</summary>
    void Stop(LevelDocument document);

    /// <summary>
    ///     While the level is playing, brings it to the present time. Also notices when it was changed. Call it before every picture. When the computer is
    ///     too slow everything becomes slower, but never less exact.
    /// </summary>
    void Follow(LevelDocument document);

    /// <summary>Runs to a time on the level's clock and stands still there. An earlier time begins from the start.</summary>
    /// <param name="document">The level.</param>
    /// <param name="seconds">Rounded to a whole step.</param>
    /// <param name="stop">Ends it on the way. The parts stay where they are then.</param>
    /// <exception cref="LevelEditException">As <see cref="Play" />; or something got stuck on the way, and the parts are where that happened.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="stop" /> was cancelled.</exception>
    void RunTo(LevelDocument document, double seconds, CancellationToken stop = default);

    /// <summary>
    ///     A piece of <see cref="RunTo" />, for a far time in a window that has to go on drawing: ask again until it is there. The result is the same.
    /// </summary>
    /// <param name="document">The level.</param>
    /// <param name="seconds">As for <see cref="RunTo" />.</param>
    /// <param name="atMost">After so long it stands still where it is. At least one step is made.</param>
    /// <returns>Whether it is there.</returns>
    /// <exception cref="LevelEditException">As <see cref="RunTo" />.</exception>
    bool RunTowards(LevelDocument document, double seconds, TimeSpan atMost);

    /// <summary>Makes sure that the level has begun to run, with time standing still. For whoever moves parts by hand.</summary>
    void Begin(LevelDocument document);

    /// <summary>Notices when the level was changed since the last time. Cheap when it was not.</summary>
    void Update(LevelDocument document);
}
