//
// Signs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Showings;

namespace Fluint.Showings;

/// <summary>What a step of a build has found in the level.</summary>
/// <param name="Box">Around all of it.</param>
/// <param name="Things">The solids that it consists of.</param>
/// <param name="Middle">For a space: a point inside of it, on its floor.</param>
internal sealed record Finding(LevelBounds Box, IReadOnlySet<StableId> Things, Vector3 Middle);

/// <summary>Looks whether a <see cref="ShowingGoal" /> is reached. It looks at the level like somebody who walks through it, with rays, so it does not matter what something was made with.</summary>
/// <remarks>The rays only meet what was made. They are very many, and a level can have trees with thousands of leaves.</remarks>
/// <param name="level">The level.</param>
/// <param name="before">What was there when the build began, which does not count.</param>
internal sealed class Signs(ISolidTriangulator triangulator, LevelDocument level, IReadOnlySet<StableId> before)
{
    // A ring of rays. Ten centimetres are seen from two metres away, a door from ten.
    private const int Around = 120;

    // A wall may have doors and windows, and a roof a chimney or a hole.
    private const double Most = 0.7;

    private const float Far = 60, Step = 0.2f;

    /// <summary>The widest gap from the floor to the ceiling that is still a door.</summary>
    private const float Widest = 3;

    /// <summary>The lowest wall that is one.</summary>
    private const float Wall = 1.5f;

    /// <summary>Everything that is made of something and that somebody has made since. What was there before may have been changed, but that is another matter.</summary>
    private readonly List<Entity> _made = [.. level.Objects().Where(entity => !before.Contains(level.IdOf(entity)) && !level.IsHidden(entity) && level.BoundsOf(entity) != null)];

    private readonly Lazy<List<Body>> _bodies = new(() => [.. level.Objects().Where(entity => !before.Contains(level.IdOf(entity)) && !level.IsHidden(entity)).Select(entity => BodyOf(triangulator, level, entity)).OfType<Body>()]);

    private readonly HashSet<StableId> _ids = [.. level.Objects().Select(level.IdOf).Where(id => !before.Contains(id))];

    /// <summary>What reaches the goal, or null.</summary>
    /// <param name="goal">Not one about a look, which is not in the level.</param>
    /// <param name="of">What <see cref="ShowingGoal.Of" /> stands for.</param>
    public Finding? Find(ShowingGoal goal, Finding? of)
    {
        return goal.Sign switch
        {
            ShowingSign.Thing => Thing(goal.Least),
            ShowingSign.Space => Space(goal.Least, of),
            ShowingSign.Opening when of != null => Openings(of).Where(opening => Fits(opening, goal)).ToList() is var all && all.Count >= goal.Count
                ? new Finding(all.Select(opening => opening.Box).Aggregate((a, b) => a.Union(b)), of.Things, of.Middle) : null,
            ShowingSign.Cover when of != null => Cover(of),
            ShowingSign.Material when of != null => Plain(of).Count <= of.Things.Count * (1 - Most) ? of : null,
            _ => null
        };
    }

    /// <summary>How many openings there are that fit, up to as many as are wanted.</summary>
    public int Count(ShowingGoal goal, Finding? of)
    {
        return goal.Sign == ShowingSign.Opening && goal.Count > 1 && of != null ? Math.Min(Openings(of).Count(opening => Fits(opening, goal)), goal.Count) : 0;
    }

    /// <summary>How far along a wall something has to be moved so that it does not lie on another opening. Zero when it is fine where it is, or when there is no better place.</summary>
    /// <param name="space">The walls.</param>
    /// <param name="drawn">Where it would be, on a wall that runs along x.</param>
    public Vector3 Free(Finding space, LevelBounds drawn)
    {
        const float beside = 0.25f;
        List<LevelBounds> taken = [.. Openings(space).Select(opening => opening.Box).Where(box => MathF.Abs(box.Center.Z - drawn.Center.Z) < 1)];
        for (var i = 0; i < 80; i++)
        {
            var by = beside * ((i + 1) / 2) * (i % 2 == 0 ? 1 : -1);
            var (from, to) = (drawn.Min.X + by - beside, drawn.Max.X + by + beside);
            if (from >= space.Box.Min.X && to <= space.Box.Max.X && !taken.Any(box => box.Max.X > from && box.Min.X < to))
            {
                return new Vector3(by, 0, 0);
            }
        }

        return Vector3.Zero;
    }

    /// <summary>The same finding as it is now, or null when nothing of it is there any more.</summary>
    public Finding? Now(Finding finding)
    {
        List<Entity> there = [.. finding.Things.Select(id => level.Registry.TryGetEntity(id, out var entity) ? entity : (Entity?)null).OfType<Entity>().Where(entity => level.BoundsOf(entity) != null)];
        return there.Count == 0 || there.Count < finding.Things.Count * Most ? null : finding with { Box = OnFloor(BoxOf(there), finding.Middle) };
    }

    /// <summary>The next thing that still has no material, for whoever wants to point at it.</summary>
    public LevelBounds? Missing(ShowingGoal goal, Finding? of)
    {
        return goal.Sign == ShowingSign.Material && of != null && Plain(of) is [var first, ..] ? level.BoundsOf(first) : null;
    }

    // Walls can begin below the floor that is between them. Doors begin on it.
    private static LevelBounds OnFloor(LevelBounds box, Vector3 middle)
    {
        return middle.Y > box.Min.Y && middle.Y < box.Center.Y ? box with { Min = box.Min with { Y = middle.Y } } : box;
    }

    private static bool IsAsLarge(LevelBounds box, Vector3 least)
    {
        var size = box.Size + new Vector3(0.01f);
        return size.Y >= least.Y && MathF.Min(size.X, size.Z) >= MathF.Min(least.X, least.Z) && MathF.Max(size.X, size.Z) >= MathF.Max(least.X, least.Z);
    }

    private LevelBounds BoxOf(IEnumerable<Entity> things)
    {
        return things.Select(entity => level.BoundsOf(entity)!.Value).Aggregate((a, b) => a.Union(b));
    }

    // A group as a whole and each part of it. The largest one is most likely what was meant.
    private Finding? Thing(Vector3 least)
    {
        return _made.Select(entity => (Entity: entity, Box: level.BoundsOf(entity)!.Value)).Where(made => IsAsLarge(made.Box, least)).OrderByDescending(made => made.Box.Size.X * made.Box.Size.Z)
            .Select(made => new Finding(made.Box, SolidsOf(made.Entity), made.Box.Center with { Y = made.Box.Max.Y })).FirstOrDefault();
    }

    private HashSet<StableId> SolidsOf(Entity entity)
    {
        return level.KindOf(entity) == LevelObjectKind.Group ? [.. level.AllMembersOf(entity).Where(member => level.KindOf(member) != LevelObjectKind.Group).Select(level.IdOf)] : [level.IdOf(entity)];
    }

    // Stands in the middle of everything that was made, and looks around.
    private Finding? Space(Vector3 least, Finding? on)
    {
        var places = _made.Select(entity => level.BoundsOf(entity)!.Value).SelectMany(box => (Vector3[])[box.Center, box.Center with { Y = box.Max.Y + 1 }]);
        places = on == null ? places : places.Prepend(on.Box.Center with { Y = on.Box.Max.Y + 1 });
        return places.Distinct().Select(place => Space(place, least)).FirstOrDefault(found => found != null);
    }

    private Finding? Space(Vector3 at, Vector3 least)
    {
        const int directions = 24;
        var walls = new HashSet<StableId>();
        var hits = 0;
        for (var i = 0; i < directions; i++)
        {
            if (First(at, Direction(i, directions)) is { } wall)
            {
                hits++;
                walls.Add(wall.Id);
            }
        }

        if (hits < directions * Most)
        {
            return null;
        }

        var floor = First(at, -Vector3.UnitY) is { } below ? below.Point.Y : level.BoundsOf(Entity(walls.First()))!.Value.Min.Y;
        var box = BoxOf(walls.Select(Entity));
        if (box.Max.Y - floor < Wall || !IsAsLarge(box, least))
        {
            return null;
        }

        // A flat ceiling belongs to it, and is no roof.
        if (First(at, Vector3.UnitY) is { } above && level.BoundsOf(Entity(above.Id)) is { } ceiling && ceiling.Size.Y < 0.5f && ceiling.Min.Y < box.Max.Y + 0.05f)
        {
            walls.Add(above.Id);
            box = box.Union(ceiling);
        }

        return new Finding(OnFloor(box, at with { Y = floor }), walls, at with { Y = floor });
    }

    // Something else that is seen from above, over most of it.
    private Finding? Cover(Finding space)
    {
        const int across = 7;
        var (box, over, covers) = (space.Box, 0, new HashSet<StableId>());
        for (var i = 0; i < across * across; i++)
        {
            var at = box.Min + box.Size * new Vector3((i % across + 0.5f) / across, 0, (i / across + 0.5f) / across);
            if (First(at with { Y = box.Max.Y + Far }, -Vector3.UnitY) is { } top && !space.Things.Contains(top.Id) && top.Point.Y > box.Max.Y - 0.3f)
            {
                over++;
                covers.Add(top.Id);
            }
        }

        return over < across * across * Most ? null : new Finding(BoxOf(covers.Select(Entity)), covers, space.Middle);
    }

    // The largest side is what one sees of a wall. Inside of a window there can be anything.
    private List<Entity> Plain(Finding finding)
    {
        return [.. finding.Things.Where(_ids.Contains).Select(Entity).Where(entity => level.TryGetSolid(entity, out var solid) && !HasMaterial(solid)).OrderByDescending(entity => level.BoundsOf(entity)!.Value.Max.Z)];
    }

    private static bool HasMaterial(Solid solid)
    {
        var sides = solid.Faces.Select(face => (face.Material, Area: PolygonMath.AreaVector(solid.Corners(face)).Length)).ToList();
        var largest = sides.Max(side => side.Area);
        return sides.Any(side => side.Area > largest * 0.8 && side.Material.Length > 0);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Doors and windows
    // ---------------------------------------------------------------------------------------------------------

    /// <param name="Box">Around it.</param>
    /// <param name="Width">From one side to the other, in metres.</param>
    /// <param name="Above">How high above the floor it begins.</param>
    private sealed record Opening(LevelBounds Box, float Width, float Above);

    private static bool Fits(Opening opening, ShowingGoal goal)
    {
        return opening.Width >= goal.Least.X && opening.Box.Size.Y >= goal.Least.Y && opening.Above >= (goal.Above ?? float.MinValue) && opening.Above <= (goal.Below ?? float.MaxValue);
    }

    /// <summary>Looks around at every height. What lets the look out, and has a wall at both sides, is an opening.</summary>
    private List<Opening> Openings(Finding space)
    {
        var (walls, floor) = (space.Things, space.Middle.Y);
        var rows = Math.Clamp((int)((space.Box.Max.Y - floor) / Step), 1, 60);
        var hits = new Vector3?[Around, rows];
        for (var row = 0; row < rows; row++)
        {
            for (var i = 0; i < Around; i++)
            {
                hits[i, row] = First(space.Middle with { Y = HeightOf(row) }, Direction(i, Around), walls)?.Point;
            }
        }

        var (seen, found) = (new bool[Around, rows], new List<Opening>());
        for (var row = 0; row < rows; row++)
        {
            for (var i = 0; i < Around; i++)
            {
                if (hits[i, row] == null && !seen[i, row] && From(i, row) is { } opening)
                {
                    found.Add(opening);
                }
            }
        }

        return found;

        float HeightOf(int row)
        {
            return floor + (row + 0.5f) * Step;
        }

        // Everything that hangs together.
        Opening? From(int first, int start)
        {
            var (cells, waiting) = (new List<(int I, int Row)>(), new Stack<(int I, int Row)>([(first, start)]));
            seen[first, start] = true;
            while (waiting.TryPop(out var cell))
            {
                cells.Add(cell);
                foreach (var (i, row) in ((int, int)[])[(cell.I + 1, cell.Row), (cell.I - 1, cell.Row), (cell.I, cell.Row + 1), (cell.I, cell.Row - 1)])
                {
                    var next = (i + Around) % Around;
                    if (row >= 0 && row < rows && !seen[next, row] && hits[next, row] == null)
                    {
                        seen[next, row] = true;
                        waiting.Push((next, row));
                    }
                }
            }

            var (low, high) = (cells.Min(cell => cell.Row), cells.Max(cell => cell.Row));

            // Its sides are where the wall goes on, in the row in which it is widest.
            var (width, sides) = (0f, new List<Vector3>());
            foreach (var row in cells.GroupBy(cell => cell.Row))
            {
                foreach (var (i, _) in row.Where(cell => hits[(cell.I + Around - 1) % Around, cell.Row] != null))
                {
                    var end = i;
                    while (hits[(end + 1) % Around, row.Key] == null && end < i + Around)
                    {
                        end++;
                    }

                    if (hits[(i + Around - 1) % Around, row.Key] is { } left && hits[(end + 1) % Around, row.Key] is { } right)
                    {
                        width = MathF.Max(width, Vector3.Distance(left, right));
                        sides.AddRange([left, right]);
                    }
                }
            }

            // Where a whole wall is missing, or one is lower than the others, is no opening. A door as high as the wall is one.
            return LevelBounds.Around(sides) is not { } box || (high == rows - 1 && width > Widest) ? null
                : new Opening(new LevelBounds(box.Min with { Y = HeightOf(low) - Step / 2 }, box.Max with { Y = HeightOf(high) + Step / 2 }), width, low * Step);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rays
    // ---------------------------------------------------------------------------------------------------------

    private static Vector3 Direction(int index, int of)
    {
        // Never exactly along a wall, or into the joint of two.
        var (sin, cos) = MathF.SinCos((index + 0.37f) * MathF.Tau / of);
        return new Vector3(cos, 0, sin);
    }

    private readonly record struct Hit(StableId Id, Vector3 Point);

    /// <param name="Id">What it is.</param>
    /// <param name="Box">Around it.</param>
    /// <param name="Corners">Three for each triangle, in the level.</param>
    private sealed record Body(StableId Id, LevelBounds Box, Vector3[] Corners);

    private static Body? BodyOf(ISolidTriangulator triangulator, LevelDocument level, Entity entity)
    {
        // A pane or the leaf of a door closes nothing.
        const float thin = 0.05f;
        var corners = new List<Vector3>();
        foreach (var piece in level.PiecesOf(entity))
        {
            if (piece.Solid is { } solid && solid.Bounds() is { } own && MathF.Min(own.Size.X, MathF.Min(own.Size.Y, own.Size.Z)) > thin)
            {
                corners.AddRange(solid.Faces.SelectMany(face => triangulator.Triangulate(solid, face).Select(index => piece.Pose.ToWorld(solid.Position(face.Vertices[index])).ToVector3())));
            }
        }

        return LevelBounds.Around(corners) is { } box ? new Body(level.IdOf(entity), box, [.. corners]) : null;
    }

    /// <summary>Whether something that was made is between two points.</summary>
    public bool IsBetween(Vector3 from, Vector3 to)
    {
        return First(from, to - from) is { } hit && Vector3.Distance(from, hit.Point) < Vector3.Distance(from, to) - 0.15f;
    }

    // What one sees first: faces that look away do not count.
    private Hit? First(Vector3 from, Vector3 direction, IReadOnlySet<StableId>? only = null)
    {
        direction = Vector3.Normalize(direction);
        var (nearest, found) = (Far * 2, (Body?)null);
        foreach (var body in _bodies.Value)
        {
            if ((only != null && !only.Contains(body.Id)) || !Meets(body.Box, from, direction))
            {
                continue;
            }

            var corners = body.Corners;
            for (var i = 0; i < corners.Length; i += 3)
            {
                var (one, other) = (corners[i + 1] - corners[i], corners[i + 2] - corners[i]);
                var across = Vector3.Cross(direction, other);
                var area = Vector3.Dot(one, across);
                if (area < 1e-7f)
                {
                    continue;
                }

                var to = from - corners[i];
                var u = Vector3.Dot(to, across) / area;
                var up = Vector3.Cross(to, one);
                var v = Vector3.Dot(direction, up) / area;
                var distance = Vector3.Dot(other, up) / area;
                if (u >= 0 && v >= 0 && u + v <= 1 && distance > 0 && distance < nearest)
                {
                    (nearest, found) = (distance, body);
                }
            }
        }

        return found == null ? null : new Hit(found.Id, from + direction * nearest);
    }

    private static bool Meets(LevelBounds box, Vector3 from, Vector3 direction)
    {
        var (near, far) = (0f, float.MaxValue);
        for (var axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(direction[axis]) < 1e-8f)
            {
                if (from[axis] < box.Min[axis] || from[axis] > box.Max[axis])
                {
                    return false;
                }

                continue;
            }

            var (a, b) = ((box.Min[axis] - from[axis]) / direction[axis], (box.Max[axis] - from[axis]) / direction[axis]);
            (near, far) = (MathF.Max(near, MathF.Min(a, b)), MathF.Min(far, MathF.Max(a, b)));
        }

        return near <= far;
    }

    private Entity Entity(StableId id)
    {
        return level.Registry.TryGetEntity(id, out var entity) ? entity : throw new InvalidOperationException($"{id} was hit, but it is not there.");
    }
}
