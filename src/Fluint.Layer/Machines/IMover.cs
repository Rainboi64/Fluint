//
// IMover.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>
///     One way in which things in a level move while it runs, such as joints or falling. <see cref="ILevelRunner" /> asks each of them for one step
///     after the other and is the only one who calls this.
/// </summary>
/// <remarks>
///     A mover writes where its own parts are with <see cref="MovingPart.Move" /> and reads the parts of the others. What it cannot do without after
///     its module was replaced has to be in <see cref="LevelMotion" />.
/// </remarks>
public interface IMover
{
    /// <summary>Looks at the level again when it was changed.</summary>
    /// <returns>Why the run cannot go on with the changed level, as a sentence, or null when it can.</returns>
    string? Update(LevelDocument document);

    /// <summary>Begins from rest and tells what can move.</summary>
    IReadOnlyList<MovingPart> Begin(LevelDocument document);

    /// <summary>Whether anything would move when time goes on: by itself, or when a hand pushes it, see <see cref="ILevelHand" />.</summary>
    /// <exception cref="LevelEditException">It should, but it cannot. The message says why.</exception>
    bool CanMove(LevelDocument document);

    /// <summary>Moves its parts by one step of <see cref="LevelMotion.TimeStep" />.</summary>
    /// <param name="document">The level.</param>
    /// <param name="step">The number of the step that this leads to.</param>
    /// <returns>Why time cannot go on, as a sentence, or null.</returns>
    string? Step(LevelDocument document, long step);

    /// <summary>
    ///     Called when every mover has made this step. Whoever has waited for what the others do in it, such as parts that loose things push, ends it here.
    /// </summary>
    /// <returns>As <see cref="Step" />.</returns>
    string? Finish(LevelDocument document, long step)
    {
        return null;
    }

    /// <summary>Called after some steps, before anybody looks: writes what else others want to know, such as <see cref="LevelMotion.Joints" />.</summary>
    void Show(LevelDocument document);

    /// <summary>Everything goes back to where it is in the level. Frees what is only needed for the run.</summary>
    void End(LevelDocument document);
}
