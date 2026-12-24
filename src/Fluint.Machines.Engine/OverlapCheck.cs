//
// OverlapCheck.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Parts that have moved into each other or into something that stands still.</summary>
internal static class OverlapCheck
{
    public static IReadOnlyList<PartOverlap> Look(LevelDocument document, MachinePlan plan, ILevelQueries queries)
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
        var found = new List<PartOverlap>();
        for (var i = 0; i < pieces.Count; i++)
        {
            for (var j = i + 1; j < pieces.Count && pieces[j].Box.Min.X < pieces[i].Box.Max.X; j++)
            {
                var (a, b) = (pieces[i], pieces[j]);
                if (a.Part == b.Part || !a.Box.Overlaps(b.Box))
                {
                    continue;
                }

                var now = Shared(a.Now, b.Now);
                if (now.Volume <= 1e-7)
                {
                    continue;
                }

                var before = Shared(a.Piece, b.Piece).Volume;
                var isJoined = joined.Contains((LinkOf(a.Part)!, LinkOf(b.Part)!));
                if (now.Volume > (isJoined ? before * 2 + 1e-5 : before * 1.5 + 1e-7))
                {
                    found.Add(new PartOverlap(a.Piece.Name, b.Piece.Name, now.Volume, now.At));
                }
            }
        }

        return [.. found.OrderByDescending(one => one.Volume)];

        Link? LinkOf(MovingPart? part)
        {
            return part == null ? ground : linkOf.GetValueOrDefault(part.Id);
        }

        (double Volume, Layer.Mathematics.Vector3 At) Shared(LevelPiece a, LevelPiece b)
        {
            var relation = queries.Compare(a.Solid!, a.Pose, b.Solid!, b.Pose);
            return relation is { Relation: SolidRelation.Overlapping, OverlapVolume: { } volume } ? (volume, relation.OverlapBounds?.Center ?? a.Pose.Position) : (0, default);
        }
    }
}
