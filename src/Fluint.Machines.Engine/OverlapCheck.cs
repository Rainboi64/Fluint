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
            var now = Shared(a.Now, b.Now);
            if (now <= 1e-7)
            {
                return;
            }

            var before = plan.SharedAtRest.GetOrAdd((a.Piece.Solid!, a.Piece.Pose, b.Piece.Solid!, b.Piece.Pose),
                static (_, pair) => pair.queries.SharedVolume(pair.a.Solid!, pair.a.Pose, pair.b.Solid!, pair.b.Pose), (queries, a: a.Piece, b: b.Piece));
            var isJoined = joined.Contains((LinkOf(a.Part)!, LinkOf(b.Part)!));
            if (now > (isJoined ? before * 2 + 1e-5 : before * 1.5 + 1e-7))
            {
                found[index] = new PartOverlap(a.Piece.Name, b.Piece.Name, now, queries.Compare(a.Now.Solid!, a.Now.Pose, b.Now.Solid!, b.Now.Pose).OverlapBounds?.Center ?? a.Now.Pose.Position);
            }
        });

        return [.. found.OfType<PartOverlap>().OrderByDescending(one => one.Volume)];

        Link? LinkOf(MovingPart? part)
        {
            return part == null ? ground : linkOf.GetValueOrDefault(part.Id);
        }

        double Shared(LevelPiece a, LevelPiece b)
        {
            return queries.SharedVolume(a.Solid!, a.Pose, b.Solid!, b.Pose);
        }
    }
}
