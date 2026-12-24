//
// MapOthers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Levels.Map;

/// <summary>How the person at the screen wants to see the others who work in the level.</summary>
public sealed class MapOthers
{
    /// <summary>Whether the views show nothing of the others: no cursors, no selections, nothing that glows. The list of who is here stays.</summary>
    public bool AreHidden
    {
        get;
        set;
    }

    /// <summary>
    ///     The <see cref="LevelSession.Work" /> of whoever's place the 3D view keeps in sight, or null. The person chooses it and it ends when they move the camera. No
    ///     command sets it, because an agent has no business moving a person's camera this way.
    /// </summary>
    public LevelWork? Following
    {
        get;
        set;
    }
}
