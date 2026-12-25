//
// SolidRounder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Rounds edges by replacing them, see <see cref="EdgeRounding" />.</summary>
public sealed class SolidRounder(ISolidTriangulator triangulator) : ISolidRounder
{
    public SolidRounding Round(Solid solid, IReadOnlyCollection<SolidEdge> edges, double size, int steps, string? material = null)
    {
        ArgumentNullException.ThrowIfNull(solid);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(steps, ISolidRounder.MostSteps);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        var rounding = new EdgeRounding(solid, edges);
        size = rounding.Fits(size, triangulator) ? size : LargestOf(rounding, size);
        return new SolidRounding(rounding.Make(size, steps, material) ?? throw DoesNotFit(), size);
    }

    public double Largest(Solid solid, IReadOnlyCollection<SolidEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(solid);
        ArgumentNullException.ThrowIfNull(edges);
        return LargestOf(new EdgeRounding(solid, edges), (solid.Bounds()?.Size ?? default).Length());
    }

    private double LargestOf(EdgeRounding rounding, double limit)
    {
        return rounding.Largest(limit, triangulator) ?? throw DoesNotFit();
    }

    private static LevelEditException DoesNotFit()
    {
        return new LevelEditException("does_not_fit", "Not even the smallest round edge fits here.",
            "Something is too close to one of the edges, or the surface goes through itself there. Try fewer edges.");
    }
}
