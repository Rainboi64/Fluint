//
// StartDesk.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Levels;

/// <summary>Whether the start screen is shown: where a person chooses what to work on. Plain data, so that it outlives the module that draws it.</summary>
/// <remarks>
///     The host shows it when nobody has said what to open. It goes away as soon as something else is open or something was built, whoever did that. So a
///     program that opens a level never has to know about it.
/// </remarks>
public sealed class StartDesk
{
    public bool IsOpen
    {
        get;
        private set;
    }

    /// <summary>What lies behind it, and its revision when the screen was shown. With another level or another revision there is something to work on, so the screen goes away.</summary>
    /// <remarks>Null as long as there is nothing. The empty level that an editor begins with is nothing yet.</remarks>
    public (LevelDocument Level, long Revision)? Behind
    {
        get;
        private set;
    }

    /// <summary>
    ///     Something from the screen that should be opened, whether the screen is shown or not: an id, such as <c>sample.chess</c>. The editor opens it as if the person had chosen it, asks about
    ///     what is not saved, and sets this to null again. It can also be the id of a build that the screen offers,
    ///     see <see cref="Showings.Showing.Invites" />: then <see cref="Showings.IShowings" /> begins it.
    /// </summary>
    public string? Wanted
    {
        get;
        set;
    }

    /// <param name="behind">What is open now, or null when nothing is.</param>
    public void Show(LevelDocument? behind = null)
    {
        IsOpen = true;
        Behind = behind == null ? null : (behind, behind.Revision);
    }

    /// <summary>Closes the screen when somebody has opened or built something. Call it once per frame.</summary>
    /// <param name="current">What is open now.</param>
    public void Follow(LevelDocument? current)
    {
        if (!IsOpen || current == null)
        {
            return;
        }

        if (Behind == null && current is { Path: null, IsModified: false })
        {
            Behind = (current, current.Revision);
        }

        if (Behind != (current, current.Revision))
        {
            Close();
        }
    }

    public void Close()
    {
        (IsOpen, Behind) = (false, null);
    }
}
