//
// LevelWork.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Miscellaneous;

namespace Fluint.Layer.Levels;

/// <summary>Where a user points: a place in the level and never one on the screen, so an agent has one without any view.</summary>
/// <param name="Position">In metres.</param>
/// <param name="Time">When they pointed there, see <see cref="LevelWork.Now" />.</param>
public sealed record LevelPointer(Vector3 Position, long Time)
{
    /// <summary>
    ///     The view they point in, or null when they need none. In a flat view nobody can tell how deep they mean, so
    ///     <see cref="Position" /> is only right in the two directions that view shows.
    /// </summary>
    public LevelView? View
    {
        get;
        init;
    }

    /// <summary>What is there, if they point at something.</summary>
    public StableId Object
    {
        get;
        init;
    }

    /// <summary>Another one every time the same user points, so that pointing at the same place again is something new.</summary>
    public long Number
    {
        get;
        init;
    }

    /// <summary>What they say about it, such as "stairs here?". One short line, or empty.</summary>
    public string Note
    {
        get;
        init;
    } = "";
}

/// <summary>An object that a user has just created or changed.</summary>
/// <param name="Time">See <see cref="LevelWork.Now" />.</param>
public readonly record struct LevelTouch(StableId Object, long Time);

/// <summary>What a user is doing in the level at this moment, for the others to see.</summary>
/// <remarks>
///     It is about the user and not about the level: never saved, never undone, and no change to the level. Whoever draws it
///     compares <see cref="Version" /> once per frame. There are no events, because a subscription would keep a module alive
///     after it was replaced. Use it from the thread of the document.
/// </remarks>
public sealed class LevelWork
{
    /// <summary>The most characters of a <see cref="LevelPointer.Note" />.</summary>
    public const int LongestNote = 80;

    /// <summary>In metres. A place beyond this is a mistake.</summary>
    public const float Farthest = 1e7f;

    // Longer than anybody shows them. When somebody changes everything at once, the first of it is enough to see that.
    private const int KeptMilliseconds = 3000, MostKept = 1000;

    private readonly List<LevelTouch> _changed = [];

    /// <summary>The clock of all times here: milliseconds, only good for comparing.</summary>
    public static long Now => Environment.TickCount64;

    /// <summary>Goes up when <see cref="Pointer" /> or <see cref="Changed" /> is another one.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>When they last did anything here, even if they only read.</summary>
    public long Seen
    {
        get;
        private set;
    } = Now;

    /// <summary>Null until they have pointed at something.</summary>
    public LevelPointer? Pointer
    {
        get;
        private set;
    }

    /// <summary>What they changed in the last seconds, oldest first. An object can be in it more than once.</summary>
    public IReadOnlyList<LevelTouch> Changed => _changed;

    /// <summary>They are still here.</summary>
    public void See()
    {
        Seen = Now;
    }

    /// <summary>Moves the pointer. A place that is no place is ignored, because this must never be a reason to refuse an edit.</summary>
    public void PointAt(Vector3 position, string? note = null, LevelView? view = null, StableId at = default)
    {
        See();
        if (!IsPlace(position))
        {
            return;
        }

        Version++;
        Pointer = new LevelPointer(position, Seen) { View = view, Object = at, Number = Version, Note = OneLine.Of(note, LongestNote) };
    }

    /// <summary>Takes over the pointer of somebody in another program. Null when they have none.</summary>
    public void Show(LevelPointer? pointer)
    {
        if (pointer == Pointer)
        {
            return;
        }

        See();
        Version++;
        Pointer = pointer;
    }

    /// <summary>Notes what they created or changed, and moves the pointer there.</summary>
    /// <param name="objects">Without what was deleted.</param>
    /// <param name="middle">The middle of it all, or null when it has no place.</param>
    public void Change(IEnumerable<StableId> objects, Vector3? middle)
    {
        See();
        Version++;
        _changed.RemoveAll(touch => Seen - touch.Time > KeptMilliseconds);
        foreach (var id in objects)
        {
            if (_changed.Count >= MostKept)
            {
                break;
            }

            _changed.Add(new LevelTouch(id, Seen));
        }

        if (middle is { } place)
        {
            PointAt(place);
        }
    }

    /// <summary>Whether a position can be one in a level: numbers, and not absurdly far away.</summary>
    public static bool IsPlace(Vector3 position)
    {
        // A comparison with something that is not a number is false.
        return Math.Abs(position.X) <= Farthest && Math.Abs(position.Y) <= Farthest && Math.Abs(position.Z) <= Farthest;
    }
}
