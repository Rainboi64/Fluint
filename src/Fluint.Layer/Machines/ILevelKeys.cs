//
// ILevelKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>
///     The keyboard in a level that runs. Somebody takes one thing over, and from then on the keys that they hold act on it: on the joints of its machine that have
///     <see cref="JointKeys" />, and on scripts that ask for a key. It knows no window: a program presses keys in the same way as a person.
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

    /// <summary>Gives it back. Its joints do what the level says again.</summary>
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

    /// <summary>All keys that move joints of the machine of something, by joint and in the order of their lists.</summary>
    IReadOnlyList<KeyUse> KeysOf(LevelDocument document, MotionId what);
}

/// <summary>One key of one joint.</summary>
public readonly record struct KeyUse(Entity Joint, JointKind Kind, JointKey Key);

/// <summary>What is taken over and which keys are held, from one step on.</summary>
/// <param name="Step">It counts for the steps after this one.</param>
/// <param name="What">What is taken over, or null.</param>
/// <param name="Keys">Those that are held, in the order of their numbers.</param>
public sealed record KeyMoment(long Step, MotionId? What, ImmutableArray<Key> Keys);
