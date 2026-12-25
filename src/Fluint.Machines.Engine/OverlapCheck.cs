//
// OverlapCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Parts that have moved into each other or into something that stands still.</summary>
internal static class OverlapCheck
{
    public static IReadOnlyList<PartOverlap> Look(LevelDocument document, MachinePlan plan, ILevelQueries queries, CancellationToken stop)
    {
        var motion = document.Motion;
        if (motion.State == MotionState.Stopped)
        {
            return [];
        }

        var pieces = document.Objects().Where(entity => !document.IsHidden(entity)).SelectMany(entity =>
        {
            var part = motion.PartOf(entity);
            return document.PiecesOf(entity).Where(piece => piece is { IsPoint: false, IsPlaceholder: false }).Select(piece =>
            {
                var now = piece with { Pose = part?.Motion.Moved(piece.Pose) ?? piece.Pose };
                return (Part: part, Piece: piece, Now: now, Box: now.Bounds()!.Value);
            });
        }).OrderBy(one => one.Box.Min.X).ToList();

        // A pin is always in its hole, and a round one with corners turns in it.
        var joined = plan.Joints.Where(joint => joint.Used != null)
            .SelectMany(joint => new[] { (joint.Used!.Part, joint.Used.On), (joint.Used.On, joint.Used.Part) }).ToHashSet();
        // What rides on an outline touches it, and where both are round the flat sides of the blocks are a hair inside each other. Deeper is not touching any more.
        var riding = plan.Joints.Where(joint => joint.Cam != null).SelectMany(joint => new[] { (Pair: (joint.Cam!.Part, joint.Cam.On), joint.Cam), (Pair: (joint.Cam.On, joint.Cam.Part), joint.Cam) }).ToLookup(one => one.Pair, one => one.Cam);
        var linkOf = plan.Parts.ToDictionary(one => one.Part.Id, one => one.Link);
        var ground = plan.Mechanisms.FirstOrDefault()?.Ground;
        var pairs = new List<(int A, int B)>();
        for (var i = 0; i < pieces.Count; i++)
        {
            for (var j = i + 1; j < pieces.Count && pieces[j].Box.Min.X < pieces[i].Box.Max.X; j++)
            {
                // What is loose lies on something, and that is a little inside of it.
                var (a, b) = (pieces[i], pieces[j]);
                if (a.Part != b.Part && a.Part is not { IsLoose: true } && b.Part is not { IsLoose: true } && a.Box.Overlaps(b.Box))
                {
                    pairs.Add((i, j));
                }
            }
        }

        var found = new PartOverlap?[pairs.Count];
        // Not all cores, because the window goes on drawing meanwhile.
        Parallel.For(0, pairs.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = stop }, index =>
        {
            var (a, b) = (pieces[pairs[index].A], pieces[pairs[index].B]);
            var (first, second) = (SurfaceOf(a.Piece), SurfaceOf(b.Piece));
            var now = queries.SharedVolume(first, a.Now.Pose, second, b.Now.Pose);
            if (now <= 1e-7)
            {
                return;
            }

            var before = plan.SharedAtRest.GetOrAdd((first, a.Piece.Pose, second, b.Piece.Pose), static (pair, queries) => queries.SharedVolume(pair.Item1, pair.Item2, pair.Item3, pair.Item4), queries);
            var links = (LinkOf(a.Part)!, LinkOf(b.Part)!);
            var most = joined.Contains(links) ? before * 2 + 1e-5 : riding.Contains(links) ? TouchOf(a.Box, b.Box, riding[links]) : before * 1.5 + 1e-7;
            if (now > most)
            {
                found[index] = new PartOverlap(a.Piece.Name, b.Piece.Name, now, queries.Compare(a.Now.Solid!, a.Now.Pose, b.Now.Solid!, b.Now.Pose).OverlapBounds?.Center ?? a.Now.Pose.Position);
            }
        });

        return [.. found.OfType<PartOverlap>().OrderByDescending(one => one.Volume)];

        // As wide as the smaller one, along the axis as far as both go, and as deep as round sides are flat.
        static double TouchOf(LevelBounds a, LevelBounds b, IEnumerable<CamRule> cams)
        {
            var most = 1e-7;
            foreach (var cam in cams)
            {
                var axis = cam.Joint.Axis;
                var (reach, middle) = ((a.Size + b.Size) / 2, a.Center - b.Center);
                var along = Math.Abs(axis.X) * (reach.X - Math.Abs(middle.X)) + Math.Abs(axis.Y) * (reach.Y - Math.Abs(middle.Y)) + Math.Abs(axis.Z) * (reach.Z - Math.Abs(middle.Z));
                most = Math.Max(most, 1e-7 + (cam.Bulge + 1e-6) * cam.Size * Math.Max(0, along));
            }

            return most;
        }

        Link? LinkOf(MovingPart? part)
        {
            return part == null ? ground : linkOf.GetValueOrDefault(part.Id);
        }

        SolidSurface SurfaceOf(LevelPiece piece)
        {
            return plan.Surfaces.GetOrAdd(piece.Solid!, static (solid, queries) => queries.SurfaceOf(solid), queries);
        }
    }
}
