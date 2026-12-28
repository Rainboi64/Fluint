//
// OldPlaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Finds for every place of a form the one that was nearest to it before the form became another one, so that its light can go with it.</summary>
internal static class OldPlaces
{
    // Fewer than so many are looked at one after the other when nothing is near.
    private const int Few = 600;

    /// <returns>The number of the old place for each new one, or -1 when nothing there looked into its direction.</returns>
    public static int[] Of(SolidForm old, SolidForm now)
    {
        var (before, places) = (PlacesOf(old), PlacesOf(now));
        var found = new int[places.Length];
        if (before.Length <= Few)
        {
            Parallel.For(0, places.Length, i => found[i] = Nearest(places[i], Enumerable.Range(0, before.Length), float.MaxValue));
            return found;
        }

        // Of all places in a cell that look the same way. Its size is that of the net, or a little more where many small faces share places.
        var size = MathF.Max(old.Spacing, now.Spacing);
        var cells = new Dictionary<(int, int, int, int), List<int>>();
        for (var i = 0; i < before.Length; i++)
        {
            var cell = CellOf(before[i]);
            if (!cells.TryGetValue(cell, out var list))
            {
                cells.Add(cell, list = []);
            }

            list.Add(i);
        }

        Parallel.For(0, places.Length, i =>
        {
            var (x, y, z, side) = CellOf(places[i]);
            found[i] = Nearest(places[i], Around(), size * size);

            IEnumerable<int> Around()
            {
                for (var cell = 0; cell < 27; cell++)
                {
                    foreach (var one in cells.GetValueOrDefault((x + (cell % 3) - 1, y + (cell / 3 % 3) - 1, z + (cell / 9) - 1, side)) ?? [])
                    {
                        yield return one;
                    }
                }
            }
        });
        return found;

        (int, int, int, int) CellOf(Vector4 place)
        {
            var normal = PackedNormal.Read(place.W);
            var (x, y, z) = (MathF.Abs(normal.X), MathF.Abs(normal.Y), MathF.Abs(normal.Z));
            var axis = x > y + 0.01f && x > z + 0.01f ? 0 : y > z + 0.01f ? 1 : 2;
            return ((int)MathF.Floor(place.X / size), (int)MathF.Floor(place.Y / size), (int)MathF.Floor(place.Z / size), (axis * 2) + (normal[axis] < 0 ? 1 : 0));
        }

        int Nearest(Vector4 place, IEnumerable<int> among, float most)
        {
            var (normal, best) = (PackedNormal.Read(place.W), -1);
            foreach (var one in among)
            {
                var other = before[one];
                var way = new Vector3(other.X - place.X, other.Y - place.Y, other.Z - place.Z);
                if (way.LengthSquared() <= most && Vector3.Dot(PackedNormal.Read(other.W), normal) > 0.7f)
                {
                    (best, most) = (one, way.LengthSquared());
                }
            }

            return best;
        }
    }

    private static Vector4[] PlacesOf(SolidForm form)
    {
        return form.Places == 0 ? [] : form.Numbers.AsSpan((int)form.Numbers[0].Z, form.Places).ToArray();
    }
}
