//
// RoundEdges.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Looks at the outlines and holes of flat faces, because that is where the round things in a level end.</summary>
public sealed class RoundEdges : IRoundEdges
{
    private const int FewestSides = 8;

    public IReadOnlyList<RoundEdge> Of(Solid solid, Pose pose)
    {
        var found = new List<RoundEdge>();
        foreach (var face in solid.Faces.Where(face => face.Vertices.Length >= FewestSides))
        {
            var normal = solid.Normal(face);
            foreach (var loop in solid.Loops(face).Where(loop => loop.Length >= FewestSides))
            {
                var corners = loop.Select(id => (Double3)solid.Position(id)).ToArray();
                var center = PolygonMath.Center(corners);
                var radius = corners.Average(corner => (corner - center).Length);
                var side = Math.Tau * radius / corners.Length;
                var isRound = radius > Solid.Tolerance && corners.All(corner => Math.Abs((corner - center).Length - radius) < Math.Max(radius * 1e-3, Solid.Tolerance / 2))
                              && corners.Select((corner, i) => (corners[(i + 1) % corners.Length] - corner).Length).All(length => length < side * 1.5 && length > side * 0.5);
                if (isRound)
                {
                    found.Add(new RoundEdge(pose.ToWorld(center), pose.DirectionToWorld(normal).Normalized(), radius, Double3.Dot(PolygonMath.AreaVector(corners), normal) < 0));
                }
            }
        }

        return [.. found.OrderByDescending(edge => edge.Radius)];
    }

    public ToothedEdge? TeethOf(Solid solid, Pose pose, Double3 center, Double3 axis)
    {
        const int fewestTeeth = 5;
        ToothedEdge? best = null;
        var (middle, along) = (pose.ToLocal(center), pose.DirectionToLocal(axis).Normalized());
        foreach (var face in solid.Faces.Where(face => face.Vertices.Length >= fewestTeeth * 2))
        {
            var normal = solid.Normal(face);
            if (Math.Abs(Double3.Dot(normal, along)) < 0.9999)
            {
                continue;
            }

            foreach (var loop in solid.Loops(face))
            {
                var corners = loop.Select(id => (Double3)solid.Position(id)).ToArray();
                var radii = corners.Select(corner => Double3.Cross(corner - middle, along).Length).ToArray();
                var (least, most) = (radii.Min(), radii.Max());
                var half = (least + most) / 2;
                if (most - least < most * 0.01 || Double3.Cross(PolygonMath.Center(corners) - middle, along).Length > (most - least) * 0.1)
                {
                    continue;
                }

                // Each tooth goes up once and down once.
                var count = radii.Where((radius, i) => radius > half && radii[(i + 1) % radii.Length] <= half).Count();
                if (count >= fewestTeeth && count > (best?.Count ?? 0))
                {
                    best = new ToothedEdge(count, least, most, Double3.Dot(PolygonMath.AreaVector(corners), normal) < 0);
                }
            }
        }

        return best;
    }
}
