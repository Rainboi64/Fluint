//
// IPlayStages.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Layer.Playing;

/// <summary>Makes the objects of a level known to what moves them while it plays, see <see cref="ILevelRunner" />.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IPlayStages : IModule
{
    /// <param name="document">The level. Its <see cref="LevelDocument.Motion" /> shows what happens on the stage.</param>
    /// <param name="isActor">
    ///     Whether an object acts by itself. A group that does is one object with all that is in it, and a copy of a prefab in which something does is opened: what is in it
    ///     is known one by one. The document is the level, or the one inside a prefab.
    /// </param>
    IPlayStage Create(LevelDocument document, Func<LevelDocument, Entity, bool> isActor);
}

/// <summary>The objects of a level that plays. The level itself stays as it is. Belongs to the main thread, except for its worlds.</summary>
public interface IPlayStage
{
    /// <summary>The actors that there are since somebody last asked: first all, then those in copies that were made meanwhile. In the order in which they act.</summary>
    IReadOnlyList<StageActor> TakeNew();

    /// <summary>The objects as somebody inside of these copies sees them: their own parts, and everything outside of copies.</summary>
    /// <param name="copies">From the outermost to the innermost. Empty for somebody outside.</param>
    /// <param name="who">Who that is, for <see cref="StageChange.By" />.</param>
    IPlayWorld From(ImmutableArray<int> copies, string who);

    /// <summary>The number of an object of the level, or -1.</summary>
    int NumberOf(StableId id);

    /// <summary>Which object of the level has a number, or none. Also for what is no thing in space.</summary>
    StableId IdOf(int number);

    /// <summary>What an object is where things move: the object of the level that it is or belongs to, or by itself when a script has made it.</summary>
    MotionId MotionOf(int number);

    /// <summary>The copies that something is in, from the outermost to the innermost.</summary>
    ImmutableArray<int> CopiesAround(int number);

    /// <summary>Everybody who is touched when something touches this one: all that fall with it, and the groups and copies that they are in. From the lowest number up.</summary>
    IReadOnlyList<int> TouchedWith(int number);

    /// <summary>Lets copies of a prefab be made.</summary>
    /// <exception cref="LevelEditException">It cannot be shown.</exception>
    void Know(string prefab);

    /// <summary>Takes over where joints have moved something to, and what falls. Before the others calculate.</summary>
    void Follow();

    /// <summary>Says that an object of the level will be moved from here, so that what is loose meets it from the start.</summary>
    /// <returns>Its parts. None when something else moves it already.</returns>
    IReadOnlyList<MovingPart> Move(int number);

    /// <summary>Lets everybody see how things are now, in <see cref="LevelDocument.Motion" />.</summary>
    void Show();

    /// <summary>What is not as the level says, by what was done from here: first the objects of the level, then what is new. What joints move and what falls is only in <see cref="LevelDocument.Motion" />.</summary>
    IReadOnlyList<StageChange> Changes();

    /// <summary>Takes over what somebody has changed in the level.</summary>
    /// <returns>Why it cannot go on, as a sentence, or null.</returns>
    string? Update();
}

/// <summary>Somebody who acts by themselves.</summary>
/// <param name="Number">The number of the object.</param>
/// <param name="Name">With the names of the copies that it is in: <c>door-1/leaf</c>.</param>
/// <param name="Source">The level, or the document inside a prefab.</param>
/// <param name="Entity">What it is there. Its components say how it acts.</param>
/// <param name="Owner">The object of the level that it is or belongs to, or null in a copy that was made while the level plays.</param>
/// <param name="Copies">The copies that it is in, from the outermost to the innermost.</param>
/// <param name="Links">For each of them, the document that the copy is in and what it is there. Null for one that was made while the level plays.</param>
public sealed record StageActor(int Number, string Name, LevelDocument Source, Entity Entity, Entity? Owner, ImmutableArray<int> Copies, ImmutableArray<(LevelDocument Source, Entity Entity)?> Links);
