//
// Showing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Showings;

/// <summary>The answer to one question about using Fluint, and the steps that show it: with the real tools and the real keys, in an example.</summary>
/// <remarks>
///     It is data and nothing else, so an agent can write one, and a module brings its own with <see cref="IShowingSource" />. No key is written into it: a step names what
///     it does, and the keys of the person are looked up when it is played. See <c>docs/articles/show-me-how.md</c>.
/// </remarks>
/// <param name="Id">Unique and never translated, with the part of the program in front: <c>map.door</c>.</param>
/// <param name="Title">What it is about, as somebody would say it: "Cut a door into a wall".</param>
/// <param name="Answer">The answer in one or two short sentences, for whoever needs no more than that.</param>
/// <param name="Steps">What is done, one after the other.</param>
public sealed record Showing(string Id, string Title, string Answer, IReadOnlyList<ShowingStep> Steps)
{
    /// <summary>What else somebody might write who wants to know this: words with spaces between, in the language of the person.</summary>
    public string? OtherWords
    {
        get;
        init;
    }

    /// <summary>The example that it is played in.</summary>
    public ShowingStage Stage
    {
        get;
        init;
    } = new("[]");

    /// <summary>
    ///     The <see cref="ShowingStep.Does" /> that begins the same in the person's own level, with what is selected there. It is only offered when that is possible now. Null
    ///     when there is no such thing.
    /// </summary>
    public string? Begins
    {
        get;
        init;
    }

    /// <summary>
    ///     What to do after <see cref="Begins" />, in one short sentence, or null when nothing is left to do. In a <see cref="IsBuild">build</see>: what is said when all of it is done.
    /// </summary>
    public string? Then
    {
        get;
        init;
    }

    /// <summary>
    ///     Whether the person builds it themselves, step by step, in a level that stays theirs. That is so when a step has a <see cref="ShowingStep.Goal" />. Nothing is played first, and there is no
    ///     example: the hand only comes when it is asked to do or to show one step.
    /// </summary>
    [JsonIgnore]
    public bool IsBuild => Steps.Any(step => step.Goal != null);

    /// <summary>
    ///     For a build: the id of the <see cref="Sample" /> that it is built in. A copy of it is opened, and its level is called like this id. Null for the level that is open.
    /// </summary>
    public string? Sample
    {
        get;
        init;
    }

    /// <summary>For a build: the line on the start screen that begins it, or null when it is only in the search.</summary>
    public string? Invites
    {
        get;
        init;
    }

    /// <summary>Who shows it, beside the pointer. Null for Fluint itself.</summary>
    public string? By
    {
        get;
        init;
    }
}

/// <summary>An example: a small level that is only there for a showing. The level of the person is not touched, and comes back afterwards.</summary>
/// <param name="Operations">What is in it, as for the command <c>level-edit</c>: one operation as JSON, or a list of them.</param>
public sealed record ShowingStage(string Operations)
{
    /// <summary>The names of the objects that are selected in the beginning.</summary>
    public IReadOnlyList<string> Selected
    {
        get;
        init;
    } = [];

    /// <summary>From where the 3D view looks at it, seen from its middle. How far away that is comes from its size.</summary>
    public Vector3 From
    {
        get;
        init;
    } = new(0.55f, 0.5f, 1);

    /// <summary>How much room there is around it, as a part of its size. More when something will be made beside it.</summary>
    public float Room
    {
        get;
        init;
    } = 0.05f;
}

/// <summary>One step. What is given of it happens in this order: the pointer goes to a place, the keys are pressed, something is typed, and then the mouse is used.</summary>
/// <param name="Says">One short sentence. The keys are shown large, so they need not be in it.</param>
public sealed record ShowingStep(string Says)
{
    /// <summary>
    ///     What is done with a key or on the wheel: the <see cref="UI.Panels.PanelAction.Id" /> or the name of the key binding, such as <c>map.edit.extrude</c>, or the id of a slice
    ///     on the wheel, such as <c>mirror</c>. It must be possible when the step begins.
    /// </summary>
    public string? Does
    {
        get;
        init;
    }

    /// <summary>What is typed: a number for what follows the mouse, or words in a field.</summary>
    public string? Types
    {
        get;
        init;
    }

    /// <summary>A key that is the same for everybody because nobody can change it, such as Enter in a field. For everything else there is <see cref="Does" />.</summary>
    public string? Presses
    {
        get;
        init;
    }

    /// <summary>Where the pointer goes, in the level.</summary>
    public Vector3? At
    {
        get;
        init;
    }

    /// <summary>What the mouse does when it is there.</summary>
    public ShowingHand Hand
    {
        get;
        init;
    }

    /// <summary>Where a <see cref="ShowingHand.Drag" /> ends, or where <see cref="ShowingHand.Move" /> goes on to.</summary>
    public Vector3? To
    {
        get;
        init;
    }

    /// <summary>Whether Shift is held during the click or the drag, which adds to what is selected.</summary>
    public bool Adds
    {
        get;
        init;
    }

    /// <summary>
    ///     In a build: how one sees that the step is done, however it was done. Then the next step comes by itself. In every other showing it stays null, because what a step changes
    ///     is written down while it plays.
    /// </summary>
    public ShowingGoal? Goal
    {
        get;
        init;
    }

    /// <summary>In a build: what the hand does for this step, one after the other. <see cref="Says" /> stays the sentence for all of it.</summary>
    public IReadOnlyList<ShowingStep> Parts
    {
        get;
        init;
    } = [];

    /// <summary>In a build: whether <see cref="Parts" /> are done again as long as something is missing, for example one wall after the other.</summary>
    public bool Repeats
    {
        get;
        init;
    }

    /// <summary>Instead of <see cref="At" />: a place at something that the person has built.</summary>
    public ShowingSpot? Spot
    {
        get;
        init;
    }

    /// <summary>Instead of <see cref="To" />.</summary>
    public ShowingSpot? ToSpot
    {
        get;
        init;
    }

    /// <summary>How many steps are scrolled at the end, up or with a minus down.</summary>
    public int Scrolls
    {
        get;
        init;
    }
}

public enum ShowingHand
{
    /// <summary>It only points.</summary>
    Points,
    Click,
    DoubleClick,
    Drag,

    /// <summary>It goes on without a button, for what follows the mouse.</summary>
    Move
}
