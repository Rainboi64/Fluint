//
// IShowings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Showings;

/// <summary>Shows people how something is done. For the main thread only.</summary>
/// <remarks>
///     A showing plays in an example of its own, see <see cref="Levels.Map.MapState.Stage" />. Then what it did is taken back, and it is the person's turn in the same example until they go
///     back to their level. A click or a key of the person ends the playing at once.
///     A <see cref="Showing.IsBuild">build</see> is different: the person does it in a level of their own, and what they have made is theirs when it ends.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IShowings : IModule
{
    /// <summary>All that the loaded modules bring.</summary>
    IReadOnlyList<Showing> All
    {
        get;
    }

    /// <summary>What goes on now, or null.</summary>
    ShowingState? Now
    {
        get;
    }

    /// <summary>Why nothing can be shown now, in a short sentence, or null when it can.</summary>
    string? WhyNot();

    /// <summary>Begins to play it, or to build it. What was shown before ends. A build that is under way waits meanwhile, unless this is one too.</summary>
    /// <exception cref="Levels.LevelEditException">It cannot be shown, and the message says why.</exception>
    void Play(Showing showing);

    /// <summary>Asks the person whether they want to see it. Nothing happens until they say yes.</summary>
    /// <exception cref="Levels.LevelEditException">Something is wrong with it, and the message says what.</exception>
    void Offer(Showing showing);

    /// <summary>Ends it, whatever goes on, and brings back the level of the person as it was. After a build it stays as it is now.</summary>
    void End();

    /// <summary>Whether <see cref="Showing.Begins" /> is possible in the level of the person now.</summary>
    bool CanBegin(Showing showing);

    /// <summary>Does <see cref="Showing.Begins" /> in the level of the person.</summary>
    /// <exception cref="Levels.LevelEditException">It is not possible now.</exception>
    void Begin(Showing showing);
}

/// <param name="Showing">Which one.</param>
/// <param name="Phase">How far it is.</param>
/// <param name="Step">Which of its steps is shown or is the next for the person, from 0.</param>
public sealed record ShowingState(Showing Showing, ShowingPhase Phase, int Step);

public enum ShowingPhase
{
    /// <summary>The person is asked whether they want to see it.</summary>
    Offered,

    /// <summary>It plays.</summary>
    Playing,

    /// <summary>The example is as it was in the beginning, and the person tries it.</summary>
    Turn,

    /// <summary>The person has done it.</summary>
    Done,

    /// <summary>The person builds it in their own level, and the step is the one that comes next.</summary>
    Building
}
