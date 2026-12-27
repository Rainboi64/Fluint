//
// ShowingGoal.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Showings;

/// <summary>How one sees that a step of a build is done: by what is in the level, and never by how it came there.</summary>
/// <remarks>
///     So it does not matter which tool somebody took, whether an agent did it, and what size it has. Only what was made since the build began counts. A step that is done stays done until it is undone,
///     or until what it made is gone.
/// </remarks>
/// <param name="Sign">What to look for.</param>
public sealed record ShowingGoal(ShowingSign Sign)
{
    /// <summary>What was found is called this in later steps, in <see cref="Of" /> and in <see cref="ShowingSpot" />.</summary>
    public string? Name
    {
        get;
        init;
    }

    /// <summary>The name of what an earlier step found, for a sign that is about something.</summary>
    public string? Of
    {
        get;
        init;
    }

    /// <summary>
    ///     The least size, in metres. Of a <see cref="ShowingSign.Thing" /> and a <see cref="ShowingSign.Space" /> all three count, and it does not matter which side is x and which is z.
    ///     An <see cref="ShowingSign.Opening" /> has a width in x and a height in y.
    /// </summary>
    public Vector3 Least
    {
        get;
        init;
    }

    /// <summary>For an <see cref="ShowingSign.Opening" />: how high above the floor its lower edge is at least, or null when it can be anywhere.</summary>
    public float? Above
    {
        get;
        init;
    }

    /// <summary>For an <see cref="ShowingSign.Opening" />: how high above the floor its lower edge is at most, or null when it can be anywhere.</summary>
    public float? Below
    {
        get;
        init;
    }

    /// <summary>For an <see cref="ShowingSign.Opening" />: how many there have to be. The <see cref="ShowingStep.Parts" /> of the step are then divided evenly among them.</summary>
    public int Count
    {
        get;
        init;
    } = 1;

    /// <summary>For a <see cref="ShowingSign.Look" />: its name.</summary>
    public string? Look
    {
        get;
        init;
    }
}

public enum ShowingSign
{
    /// <summary>Something was made.</summary>
    Thing,

    /// <summary>A place has walls all around, whatever they are made of. Doors and windows in them do not matter.</summary>
    Space,

    /// <summary>There is a hole in the walls of a <see cref="Space" /> through which one can look out.</summary>
    Opening,

    /// <summary>Something else lies over most of a <see cref="Space" />, higher than its walls and its ceiling.</summary>
    Cover,

    /// <summary>Most parts of something have a material.</summary>
    Material,

    /// <summary>A 3D view has a look.</summary>
    Look
}

/// <summary>A place at something that is there now, wherever the person has put it and however large it is.</summary>
/// <param name="Of">
///     The <see cref="ShowingGoal.Name" /> of what an earlier step found. An empty text is what the step itself still misses, such as the next wall without a material.
/// </param>
/// <param name="Part">Where in the box around it: 0 is the side with the lowest number, 1 the other one. So [0.5, 1, 1] is the middle of its upper edge in the south.</param>
/// <param name="By">So many metres further.</param>
public sealed record ShowingSpot(string Of, Vector3 Part, Vector3 By = default);
