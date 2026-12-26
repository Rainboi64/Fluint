//
// ILevelKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>
///     The keyboard in a level that runs. Somebody takes one thing over, and from then on the scripts on it hear the keys that they hold. What a key does is only said in
///     scripts. It knows no window: a program presses keys in the same way as a person.
/// </summary>
/// <remarks>
///     <para>Keys count for whole steps. What was held in which step is part of the run (<see cref="LevelMotion.KeyMoments" />), so the same keys in the same steps always give the same result,
///     and a run to an earlier time presses them again.</para>
///     <para>It writes into <see cref="LevelMotion" />, and <see cref="ILevelRunner" /> carries it out, so somebody goes on driving when a module is replaced. In a shared level everybody runs the
///     level for themselves, and so holds their own thing.</para>
/// </remarks>
/// <example>
///     <code>
///         keys.Take(level, new MotionId(level.IdOf(cart)));
///         keys.Press(level, [Key.W], 0, 2);         // For two seconds from now on.
///         runner.RunTo(level, 3);
///     </code>
/// </example>
[Initialization(InitializationMethod.Singleton)]
public interface ILevelKeys : IModule
{
    /// <summary>Takes something over. What was taken before gets no keys any more. Begins the run if the level stands still, but does not play it.</summary>
    /// <returns>Whether it is there.</returns>
    bool Take(LevelDocument document, MotionId what);

    /// <summary>Gives it back.</summary>
    void LetGo(LevelDocument document);

    /// <summary>Says which keys are held from now on, and forgets what was planned. Can be said again and again; nothing happens when they are the same.</summary>
    void Press(LevelDocument document, IReadOnlyCollection<Key> keys);

    /// <summary>Plans to hold keys for some time, besides those that are held then anyway.</summary>
    /// <param name="document">The level.</param>
    /// <param name="keys">Which ones.</param>
    /// <param name="after">In how many seconds of the level's clock.</param>
    /// <param name="seconds">For how long.</param>
    /// <exception cref="LevelEditException">Nothing is taken over.</exception>
    void Press(LevelDocument document, IReadOnlyCollection<Key> keys, double after, double seconds);

    /// <summary>Whether a level can have this key. Esc always gives the keyboard back, and what is pressed with Cmd or Ctrl belongs to the program.</summary>
    static bool IsFree(Key key)
    {
        return key is not (Key.Unknown or Key.Escape or Key.LeftControl or Key.RightControl or Key.LeftSuper or Key.RightSuper);
    }
}

/// <summary>Something is taken over from outside, or given back.</summary>
/// <param name="What">What is taken over. Null when it is given back.</param>
public readonly record struct KeyTake(MotionId? What);

/// <summary>What somebody outside of the level does with the keyboard, from one step on. What scripts take over is not in it, because they do the same again in the next run.</summary>
/// <param name="Step">It counts for the steps after this one.</param>
/// <param name="Take">What changes about what is taken over, or null when that stays as it is.</param>
/// <param name="Keys">Those that are held, in the order of their numbers.</param>
public sealed record KeyMoment(long Step, KeyTake? Take, ImmutableArray<Key> Keys);

/// <summary>How a script wants the view of whoever drives to go along with something. It changes nothing in the level.</summary>
/// <param name="What">What it goes along with.</param>
/// <param name="Distance">How far behind it, in metres.</param>
/// <param name="Height">How far above its middle, in metres.</param>
/// <param name="Soft">How many seconds it takes to come behind it when it turns. 0 for at once.</param>
public readonly record struct MotionCamera(MotionId What, double Distance, double Height, double Soft);
