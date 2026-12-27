//
// BoxIndex.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Levels;

/// <summary>Finds things by the boxes around them without looking at all of them: each half of them has a box of its own, and so on. It never changes.</summary>
/// <param name="things">With the box around each.</param>
internal sealed class BoxIndex<T>(IReadOnlyList<(T Thing, LevelBounds Box)> things)
{
    private const int Few = 8;

    private readonly Part? _whole = things.Count == 0 ? null : Divide([.. things]);

    private sealed record Part(LevelBounds Box, (T Thing, LevelBounds Box)[]? Things, Part? First, Part? Second);

    /// <summary>All whose boxes touch this one, in no particular order.</summary>
    public IEnumerable<T> In(LevelBounds box)
    {
        if (_whole == null)
        {
            yield break;
        }

        var waiting = new Stack<Part>();
        waiting.Push(_whole);
        while (waiting.TryPop(out var part))
        {
            if (!Touch(part.Box, box))
            {
                continue;
            }

            if (part.Things == null)
            {
                waiting.Push(part.First!);
                waiting.Push(part.Second!);
                continue;
            }

            foreach (var (thing, own) in part.Things)
            {
                if (Touch(own, box))
                {
                    yield return thing;
                }
            }
        }
    }

    private static Part Divide(Span<(T Thing, LevelBounds Box)> things)
    {
        var around = things[0].Box;
        foreach (ref readonly var thing in things)
        {
            around = around.Union(thing.Box);
        }

        if (things.Length <= Few)
        {
            return new Part(around, things.ToArray(), null, null);
        }

        var size = around.Size;
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        things.Sort((a, b) => (a.Box.Min[axis] + a.Box.Max[axis]).CompareTo(b.Box.Min[axis] + b.Box.Max[axis]));
        return new Part(around, null, Divide(things[..(things.Length / 2)]), Divide(things[(things.Length / 2)..]));
    }

    private static bool Touch(in LevelBounds a, in LevelBounds b)
    {
        return a.Min.X <= b.Max.X && b.Min.X <= a.Max.X && a.Min.Y <= b.Max.Y && b.Min.Y <= a.Max.Y && a.Min.Z <= b.Max.Z && b.Min.Z <= a.Max.Z;
    }
}
