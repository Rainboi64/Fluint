//
// JointFinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Engine;

/// <summary>
///     Looks at what the round things of a part go through. Where nothing goes through anything, the form of the part and what it touches decide.
/// </summary>
public sealed class JointFinder(IRoundEdges edges, ILevelQueries queries, IMatter matter) : IJointFinder
{
    // Metres. What is as near as this touches, and what shares less than this along an axis does not.
    private const double Near = 3e-3, LeastShared = 1e-3;

    // A gap or a hole that is this much larger than what is in it is no bearing.
    private const double LeastFit = 0.6;

    private readonly PartForm _form = new(edges, queries);

    // How sure it is that the part turns on something, the surest last.
    private enum Hold
    {
        Beside,
        Through,
        Against,
        Within,
        Fits
    }

    // Something that holds the part on an axis: how, over which stretch, and whether it has the hole and the part the pin.
    private sealed record Holder(AxisLine Line, Entity On, Hold Hold, Stretch Where, double Length, double HoleLength);

    private sealed record Neighbour(Entity On, LevelPiece Piece, bool Moves, bool IsLoose);

    public JointGuess? Find(LevelDocument document, JointQuestion question)
    {
        var carriers = CarriersOf(document);
        IReadOnlyList<Entity> possible = question.IsPart ? [question.Object] : PartChoice.Possible(document, question.Object, question.On);
        var widest = possible[^1];
        var given = question.Axis is { Length: > 1e-6 } way ? (Double3?)way.Normalized() : null;
        var joint = JointOf(document, widest, question);
        if (joint is { } known && !IsAnother(document, known, question))
        {
            var row = document.Registry.Get<Joint>(known);
            var pose = document.PoseOf(known);
            return new JointGuess(widest, row.Kind, pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized(), EntityOf(document, row.On)) { Joint = known };
        }

        // The largest group that turns on something outside of it. A group with other groups in it is a whole machine and hardly ever a part. And the
        // blocks of a part only move on each other when one is a pin in the hole of the other.
        var whole = possible.LastOrDefault(part => !IsMachine(document, part, question.Object), possible[0]);
        var inside = false;
        foreach (var part in possible.Reverse())
        {
            var pieces = PiecesOf(document, part);
            var least = inside ? Hold.Fits : part == whole || possible.Count == 1 ? Hold.Against : Hold.Within;
            inside |= part == whole;
            if (pieces.Count > 0 && ByRound(part, pieces, NeighboursOf(document, part, pieces, question, carriers), question, given, least) is { } round)
            {
                return round;
            }
        }

        var all = PiecesOf(document, whole);
        return all.Count == 0 ? null : ByForm(document, whole, all, NeighboursOf(document, whole, all, question, carriers), question, given);
    }

    private static bool IsMachine(LevelDocument document, Entity group, Entity pointed)
    {
        var way = PartChoice.Around(document, pointed);
        return document.MembersOf(group).Any(member => !way.Contains(member) && document.MembersOf(member).Count > 0 && document.KindOf(member) == LevelObjectKind.Group);
    }

    // ---- What has a joint already ----

    private static Entity? JointOf(LevelDocument document, Entity part, JointQuestion question)
    {
        var id = document.IdOf(part);
        var own = new List<Entity>();
        foreach (var row in document.Registry.View<Joint>())
        {
            if (row.Item1.Part == id && row.Item1.Carries)
            {
                own.Add(row.Entity);
            }
        }

        // With several, the one whose axis is nearest to the mouse.
        var near = question.Round?.Center ?? question.Near;
        return own.Count == 0 ? null : own.OrderBy(entity =>
        {
            var pose = document.PoseOf(entity);
            return near is { } point ? Double3.Cross(point - pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0))).Length : 0;
        }).ThenBy(document.IdOf).First();
    }

    // A rod turns on two things. Who asks for a hinge and points at its other end means a second one.
    private static bool IsAnother(LevelDocument document, Entity joint, JointQuestion question)
    {
        if (question is not { Kind: { } kind, Round: { } round } || document.Registry.Get<Joint>(joint).Kind == JointKind.Fixed)
        {
            return false;
        }

        var pose = document.PoseOf(joint);
        return kind == JointKind.Hinge && !new AxisLine(pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized()).Has(round.Center, round.Axis);
    }

    private static Dictionary<StableId, List<StableId>> CarriersOf(LevelDocument document)
    {
        var found = new Dictionary<StableId, List<StableId>>();
        foreach (var row in document.Registry.View<Joint>())
        {
            if (row.Item1.Carries)
            {
                (found.TryGetValue(row.Item1.Part, out var list) ? list : found[row.Item1.Part] = []).Add(row.Item1.On);
            }
        }

        return found;
    }

    private static Entity? EntityOf(LevelDocument document, StableId id)
    {
        return !id.IsNone && document.Registry.TryGetEntity(id, out var entity) ? entity : null;
    }

    // ---- What is around it ----

    private List<LevelPiece> PiecesOf(LevelDocument document, Entity part)
    {
        return [.. document.AllMembersOf(part).Prepend(part).SelectMany(one => matter.PiecesOf(document, one))];
    }

    private List<Neighbour> NeighboursOf(LevelDocument document, Entity part, List<LevelPiece> pieces, JointQuestion question, Dictionary<StableId, List<StableId>> carriers)
    {
        var bounds = pieces.Select(piece => piece.Bounds()).Aggregate(LevelBounds.Union)!.Value;
        var reach = new Vector3(Math.Max(Math.Max(bounds.Size.X, bounds.Size.Y), bounds.Size.Z) / 2 + (float)Near);
        var box = new LevelBounds(bounds.Min - reach, bounds.Max + reach);
        var own = document.AllMembersOf(part).Prepend(part).ToHashSet();
        var allowed = question.On is { } on ? document.AllMembersOf(on).Prepend(on).ToHashSet() : null;
        var except = question.Except is { } pushes ? PartChoice.Of(document, pushes, part) : (Entity?)null;
        var (id, found) = (document.IdOf(part), new List<Neighbour>());
        foreach (var entity in question.IsOnLevel ? [] : document.Objects())
        {
            // The boxes are enough here, because whatever is near is measured exactly later.
            if (own.Contains(entity) || allowed?.Contains(entity) == false || document.KindOf(entity) == LevelObjectKind.Group || document.BoundsOf(entity) is not { } reached || !box.Overlaps(reached))
            {
                continue;
            }

            var around = PartChoice.Around(document, entity);
            if (except is { } outer && around.Contains(outer))
            {
                continue;
            }

            var mover = around.Select(document.IdOf).FirstOrDefault(carriers.ContainsKey);
            if (!mover.IsNone && IsCarriedBy(mover, id, carriers))
            {
                continue;
            }

            var other = question.On ?? PartChoice.Of(document, entity, part);
            var isLoose = around.Exists(document.Registry.Has<Loose>);
            found.AddRange(matter.PiecesOf(document, entity).Where(piece => piece.Bounds() is { } theirs && box.Overlaps(theirs))
                .Select(piece => new Neighbour(other, piece, !mover.IsNone, isLoose)));
        }

        // What falls away holds nothing, unless it is all there is.
        return found.Exists(one => !one.IsLoose) ? found.FindAll(one => !one.IsLoose) : found;
    }

    private static bool IsCarriedBy(StableId what, StableId part, Dictionary<StableId, List<StableId>> carriers)
    {
        var (open, seen) = (new Stack<StableId>([what]), new HashSet<StableId>());
        while (open.TryPop(out var one))
        {
            if (one == part)
            {
                return true;
            }

            if (seen.Add(one) && carriers.TryGetValue(one, out var next))
            {
                next.ForEach(open.Push);
            }
        }

        return false;
    }

    // ---- What is round and goes through something ----

    private JointGuess? ByRound(Entity part, List<LevelPiece> pieces, List<Neighbour> others, JointQuestion question, Double3? given, Hold least)
    {
        if (others.Count == 0)
        {
            return null;
        }

        var lines = _form.LinesOf(pieces).Where(line => given is not { } axis || Double3.Cross(line.Axis, axis).Length < 1e-3).ToList();
        var holders = lines.SelectMany(line => HoldersOf(line, pieces, others)).Where(holder => holder.Hold >= least).ToList();
        if (holders.Count == 0)
        {
            return null;
        }

        var movers = others.Where(one => one.Moves).Select(one => one.On).ToHashSet();
        var best = holders.OrderByDescending(IsMeant).ThenByDescending(holder => holder.Hold == Hold.Fits && question.Kind == JointKind.Slider && IsInSleeve(holder, pieces))
            .ThenByDescending(holder => Rank(holder.Hold)).ThenByDescending(holder => holder.Line.Radius).ThenByDescending(holder => holder.Hold)
            .ThenBy(holder => movers.Contains(holder.On)).ThenByDescending(holder => holder.Length).First();
        var kind = question.Kind ?? (IsInSleeve(best, pieces) ? JointKind.Slider : JointKind.Hinge);

        // Another axis that is just as good, on something that moves another way.
        var open = question.On != null || question.IsOnLevel || IsMeant(best) ? []
            : holders.Where(holder => holder.Line != best.Line && holder.On != best.On && Rank(holder.Hold) == Rank(best.Hold) && holder.Line.Radius > best.Line.Radius * 0.5
                                      && (movers.Contains(holder.On) || movers.Contains(best.On))).Select(holder => holder.On).Distinct().ToList();
        return new JointGuess(part, kind, best.Line.Point + best.Line.Axis * best.Where.Middle, Forward(best.Line.Axis), question.IsOnLevel ? null : best.On)
        {
            Others = open.Count > 0 ? [best.On, .. open] : []
        };

        bool IsMeant(Holder holder)
        {
            return question.Round is { } round && holder.Line.Has(round.Center, round.Axis);
        }
    }

    // A pin in its hole and two things that go through each other are both sure.
    private static int Rank(Hold hold)
    {
        return hold >= Hold.Within ? 2 : hold == Hold.Against ? 1 : 0;
    }

    // Shorter than the hole it fits in, like a piston: it goes along and does not turn.
    private static bool IsInSleeve(Holder holder, List<LevelPiece> pieces)
    {
        var (u, v) = PolygonMath.PlaneAxes(holder.Line.Axis);
        return holder.Hold == Hold.Fits && holder.HoleLength > 0 && PartForm.BoxOf(pieces, [holder.Line.Axis, u, v]).A.Length < holder.HoleLength;
    }

    private IEnumerable<Holder> HoldersOf(AxisLine line, List<LevelPiece> pieces, List<Neighbour> others)
    {
        var own = pieces.SelectMany(piece => _form.Inside(piece, line.Point, line.Axis)).ToList();
        var ownHoles = HolesOf(line, line.Edges);
        foreach (var other in others.GroupBy(one => one.On))
        {
            var (theirs, theirEdges) = (new List<Stretch>(), new List<RoundEdge>());
            foreach (var one in other)
            {
                theirs.AddRange(_form.Inside(one.Piece, line.Point, line.Axis));
                theirEdges.AddRange(_form.RoundOf(one.Piece).Where(edge => line.Has(edge.Center, edge.Axis)));
            }

            Holder? best = null;

            // The part is the pin.
            foreach (var (hole, radius, isWhole) in HolesOf(line, theirEdges))
            {
                foreach (var pin in own)
                {
                    Offer(hole.Shared(pin), IsFit(line.Edges, radius) ? isWhole ? Hold.Fits : Hold.Against : Hold.Beside, hole.Length);
                }
            }

            // The part has the hole.
            foreach (var (hole, radius, isWhole) in ownHoles)
            {
                foreach (var pin in theirs)
                {
                    Offer(hole.Shared(pin), IsFit(theirEdges, radius) ? isWhole ? Hold.Fits : Hold.Against : Hold.Through, 0);
                }
            }

            foreach (var mine in own)
            {
                foreach (var stretch in theirs)
                {
                    var shared = mine.Shared(stretch);
                    if (shared.Length > LeastShared)
                    {
                        Offer(shared, Hold.Within, 0);
                    }
                    else if (shared.Length > -Near)
                    {
                        Offer(new Stretch(shared.To, shared.From), Hold.Against, 0);
                    }
                }
            }

            if (best != null)
            {
                yield return best;
            }

            void Offer(Stretch where, Hold hold, double hole)
            {
                if (where.Length < (hold == Hold.Against ? 0 : LeastShared) || best is { } before && before.Hold > hold)
                {
                    return;
                }

                best = best is { } same && same.Hold == hold
                    ? same with { Length = same.Length + where.Length, HoleLength = Math.Max(same.HoleLength, hole), Where = where.Length > same.Where.Length ? where : same.Where }
                    : new Holder(line, other.Key, hold, where, where.Length, hole);
            }
        }
    }

    // One arc is only a round corner that something lies in, such as a cable around a wheel. Two halves of a bearing are a hole.
    private static List<(Stretch Where, double Radius, bool IsWhole)> HolesOf(AxisLine line, List<RoundEdge> edges)
    {
        var found = new List<(Stretch, double, bool)>();
        foreach (var same in edges.Where(edge => edge.IsHole).GroupBy(edge => Math.Round(edge.Radius, 3)))
        {
            var places = new List<(double At, int Arcs)>();
            foreach (var edge in same.OrderBy(edge => line.Along(edge.Center)))
            {
                var (at, arcs) = (line.Along(edge.Center), edge.IsWhole ? 2 : 1);
                if (places.Count > 0 && at - places[^1].At < LeastShared)
                {
                    places[^1] = (places[^1].At, places[^1].Arcs + arcs);
                }
                else
                {
                    places.Add((at, arcs));
                }
            }

            // A hole goes from one round edge to the next one. One that is alone goes a little into the block.
            if (places.Count == 1)
            {
                places.Add((places[0].At + (Double3.Dot(same.First().Axis, line.Axis) > 0 ? -same.Key : same.Key), places[0].Arcs));
                places.Sort();
            }

            for (var i = 0; i + 1 < places.Count; i += 2)
            {
                found.Add((new Stretch(places[i].At, places[i + 1].At), same.Key, Math.Min(places[i].Arcs, places[i + 1].Arcs) > 1));
            }
        }

        return found;
    }

    private static bool IsFit(List<RoundEdge> pin, double hole)
    {
        return pin.Exists(edge => !edge.IsHole && edge.Radius <= hole * 1.05 && edge.Radius >= hole * LeastFit);
    }

    // ---- What stands, lies or hangs ----

    private JointGuess ByForm(LevelDocument document, Entity part, List<LevelPiece> pieces, List<Neighbour> others, JointQuestion question, Double3? given)
    {
        // A block has its own directions, a group those of the level.
        var pose = document.TryGetSolid(part, out _) ? document.PoseOf(part) : Pose.Identity;
        Double3[] axes = [Direction(1, 0, 0), Direction(0, 1, 0), Direction(0, 0, 1)];
        var box = PartForm.BoxOf(pieces, axes);
        var up = Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(axes[axis].Y));
        var touching = ContactsOf(pieces, others, axes);
        if (question.On == null)
        {
            // What is round where the part lies on it, like a cam, pushes the part and does not hold it.
            var pushes = touching.Where(one => PartForm.IsCurvedAlong(one.Piece, axes[one.Normal])).Select(one => one.On).ToHashSet();
            pushes.ExceptWith(touching.Where(one => !PartForm.IsCurvedAlong(one.Piece, axes[one.Normal])).Select(one => one.On));
            touching.RemoveAll(one => pushes.Contains(one.On));
            others = others.FindAll(one => !pushes.Contains(one.On));
        }

        // What lies on a floor does not hold the floor. A beam that something hangs from is not smaller than that.
        var contacts = touching
            .Where(one => one.Normal != up || one.IsBelow || Enumerable.Range(0, 3).Any(axis => axis != up && one.Other[axis].Length >= box[axis].Length)).ToList();
        var middle = axes[0] * box.A.Middle + axes[1] * box.B.Middle + axes[2] * box.C.Middle;

        var held = contacts.Count == 0 ? null
            : contacts.OrderBy(one => one.Moves).ThenByDescending(one => one.Normal == up && one.IsBelow).ThenByDescending(one => one.Area).First();
        var round = RoundOf(pieces, axes, box, question, given);
        if (round != null && question.Kind != JointKind.Slider)
        {
            return Guess(JointKind.Hinge, round.Point + round.Axis * round.Along(middle), round.Axis, held?.On);
        }

        if (question.Kind != JointKind.Slider && held != null && HingeAt(held, box, up, given is { } way ? AxisNear(way) : null) is { } hinge && (question.Kind == JointKind.Hinge || hinge.IsClear))
        {
            return Guess(JointKind.Hinge, axes[0] * hinge.At[0] + axes[1] * hinge.At[1] + axes[2] * hinge.At[2], given ?? axes[hinge.Axis], held.On);
        }

        if (question.Kind == JointKind.Hinge)
        {
            return Guess(JointKind.Hinge, middle, given ?? axes[Enumerable.Range(0, 3).Where(axis => axis != up).MinBy(axis => box[axis].Length)], held?.On);
        }

        var along = given ?? (round?.Axis is { } own ? own : axes[SlideOf(held, box, others, axes, up)]);
        return Guess(JointKind.Slider, middle, along, held?.On ?? NextAlong(pieces, others, along));

        Double3 Direction(double x, double y, double z)
        {
            return pose.DirectionToWorld(new Double3(x, y, z)).Normalized();
        }

        int AxisNear(Double3 direction)
        {
            return Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(Double3.Dot(axes[axis], direction)));
        }

        JointGuess Guess(JointKind kind, Double3 at, Double3 axis, Entity? on)
        {
            // On two things that both move, it would move with either of them.
            List<Entity> open = question.On != null || question.IsOnLevel || held is not { Moves: true } || on != held.On ? []
                : [.. contacts.Where(one => one.On != held.On && one.Normal == held.Normal && one.Area > held.Area * 0.5).Select(one => one.On).Distinct()];
            return new JointGuess(part, kind, at, Forward(axis), question.IsOnLevel ? null : question.On ?? on)
            {
                Others = open.Count > 0 ? [held!.On, .. open] : []
            };
        }
    }

    // What makes a whole part round: a wheel, a rod, or the hole that somebody points at.
    private AxisLine? RoundOf(List<LevelPiece> pieces, Double3[] axes, TurnedBox box, JointQuestion question, Double3? given)
    {
        var lines = _form.LinesOf(pieces).Where(line => given is not { } axis || Double3.Cross(line.Axis, axis).Length < 1e-3).ToList();
        if (question.Round is { } round && lines.Find(line => line.Has(round.Center, round.Axis)) is { } meant)
        {
            return meant;
        }

        return lines.Where(line =>
        {
            var (u, v) = PolygonMath.PlaneAxes(line.Axis);
            var across = PartForm.BoxOf(pieces, [line.Axis, u, v]);
            return line.Radius > Math.Max(across.B.Length, across.C.Length) * 0.4;
        }).MaxBy(line => line.Radius);
    }

    private sealed record Contact(Entity On, bool Moves, TurnedBox Where, int Normal, bool IsBelow, double Area, TurnedBox Other, LevelPiece Piece);

    private List<Contact> ContactsOf(List<LevelPiece> pieces, List<Neighbour> others, Double3[] axes)
    {
        var found = new List<Contact>();
        var own = pieces.Select(piece => (Piece: piece, Box: PartForm.BoxOf([piece], axes))).ToList();
        foreach (var other in others)
        {
            var theirs = PartForm.BoxOf([other.Piece], axes);
            foreach (var (piece, box) in own)
            {
                var shared = box.Shared(theirs);
                if (Enumerable.Range(0, 3).Any(axis => shared[axis].Length < -Near) || (!IsStraight(piece) || !IsStraight(other.Piece)) && !_form.Touches(piece, other.Piece, Near))
                {
                    continue;
                }

                // It lies on the side where the two are the least in each other.
                var normal = Enumerable.Range(0, 3).MinBy(axis => shared[axis].Length);
                var area = Enumerable.Range(0, 3).Where(axis => axis != normal).Aggregate(1.0, (size, axis) => size * Math.Max(shared[axis].Length, 1e-4));
                found.Add(new Contact(other.On, other.Moves, shared, normal, Double3.Dot(axes[normal], new Double3(0, Math.Sign(theirs[normal].Middle - box[normal].Middle), 0)) < 0, area, theirs, other.Piece));
            }
        }

        return found;

        bool IsStraight(LevelPiece piece)
        {
            return piece.Box != null || piece.Solid!.AsBox() != null && axes.All(axis => IsAlong(piece.Pose.DirectionToLocal(axis)));
        }

        static bool IsAlong(Double3 direction)
        {
            return Math.Max(Math.Abs(direction.X), Math.Max(Math.Abs(direction.Y), Math.Abs(direction.Z))) > 0.9999;
        }
    }

    // A bar turns about where it is held, a door about the edge that it hangs on.
    private static (double[] At, int Axis, bool IsClear)? HingeAt(Contact held, TurnedBox box, int up, int? given)
    {
        var sizes = Enumerable.Range(0, 3).OrderByDescending(axis => box[axis].Length).ToArray();
        var at = Enumerable.Range(0, 3).Select(axis => axis == held.Normal ? box[axis].Middle : held.Where[axis].Middle).ToArray();
        var flat = Enumerable.Range(0, 3).Where(axis => axis != held.Normal).OrderByDescending(axis => held.Where[axis].Length).ToArray();
        var isBar = box[sizes[0]].Length > box[sizes[1]].Length * 3;
        if (isBar && held.Normal == sizes[0])
        {
            // It stands on its end or hangs from it.
            at[held.Normal] = held.Where[held.Normal].Middle;
            var level = Enumerable.Range(0, 3).Where(axis => axis != sizes[0] && axis != up).MinBy(axis => box[axis].Length);
            return (at, given ?? level, true);
        }

        if (isBar && held.Where[sizes[0]].Length < box[sizes[0]].Length * 0.4)
        {
            return (at, given ?? held.Normal, true);
        }

        var isEdge = box[flat[0]].Length > box[flat[1]].Length * 4 && box[held.Normal].Length > box[flat[1]].Length * 2
                     && held.Where[flat[0]].Length > box[flat[0]].Length * 0.1 && held.Where[flat[1]].Length > box[flat[1]].Length * 0.8;
        if (isEdge)
        {
            at[held.Normal] = held.Where[held.Normal].Middle;
            return (at, given ?? flat[0], true);
        }

        return (at, given ?? held.Normal, false);
    }

    // Along what it lies on. On a wall, and on nothing, up and down.
    private static int SlideOf(Contact? held, TurnedBox box, List<Neighbour> others, Double3[] axes, int up)
    {
        if (held == null || held.Normal != up || !held.IsBelow)
        {
            return up;
        }

        var flat = Enumerable.Range(0, 3).Where(axis => axis != up).ToArray();
        var rail = PartForm.BoxOf(others.Where(one => one.On == held.On).Select(one => one.Piece), axes);
        return Longer(held.Other) ?? Longer(rail) ?? Longer(box) ?? flat[0];

        int? Longer(TurnedBox one)
        {
            var (a, b) = (one[flat[0]].Length, one[flat[1]].Length);
            return a > b * 1.25 ? flat[0] : b > a * 1.25 ? flat[1] : null;
        }
    }

    // What hangs in the air hangs on what is next along its way, rather above it than below.
    private static Entity? NextAlong(List<LevelPiece> pieces, List<Neighbour> others, Double3 along)
    {
        var (u, v) = PolygonMath.PlaneAxes(along);
        Double3[] axes = [along.Y < 0 ? -along : along, u, v];
        var box = PartForm.BoxOf(pieces, axes);
        return others.Select(other => (other.On, Box: PartForm.BoxOf([other.Piece], axes)))
            .Where(other => box.B.Shared(other.Box.B).Length > 0 && box.C.Shared(other.Box.C).Length > 0)
            .OrderByDescending(other => other.Box.A.Middle > box.A.Middle).ThenByDescending(other => box.A.Shared(other.Box.A).Length).Select(other => (Entity?)other.On).FirstOrDefault();
    }

    // Pointing to where more of its numbers are positive, so that all hinges of a machine count the same way.
    private static Double3 Forward(Double3 axis)
    {
        var sum = axis.X + axis.Y + axis.Z;
        return (Math.Abs(sum) > 1e-6 ? sum < 0 : axis.X < -1e-6 || Math.Abs(axis.X) <= 1e-6 && axis.Y < 0) ? -axis : axis;
    }
}
