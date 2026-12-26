//
// CatchFinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Editor.Map.Scene;

namespace Fluint.Editor.Map.Catching;

/// <summary>Finds what is near the mouse, for <see cref="IMapContext.Catch" />.</summary>
/// <remarks>
///     First everything close to the mouse on the screen is collected, points and lines. Then the nearest point wins, and when there is none, the
///     nearest line. Whether something is hidden behind something else costs the most, so only the ones that would win are asked for that.
/// </remarks>
internal sealed class CatchFinder(MapScene scene, IEnumerable<SceneObject> near, MapView view, Vector2 pointer, CatchOptions options, float step, IRoundEdges? rounds) : ICatchCollector
{
    /// <summary>How far from the mouse, in points of the screen, something is caught.</summary>
    public const float PointReach = 9, LineReach = 6;

    /// <summary>With <see cref="CatchOptions.Line" />: what is further than this from where the thing would be is not meant.</summary>
    public const float FarFromHand = 60;

    // Two that are this close together on the screen are equally near.
    private const float Tie = 1;

    // Of a net of thousands of lines on one spot only the nearest can cross.
    private const int MostLines = 24;

    // More than this many hidden ones over each other, and nobody means what is behind them.
    private const int MostHidden = 12;

    // Closer together than this, in metres, two places are one.
    private const float Same = 1e-3f;

    private const float Endless = 1e4f;

    private readonly MapRay _ray = view.RayAt(pointer);
    private readonly HashSet<StableId>? _except = options.Except is { Count: > 0 } except ? [.. except] : null;
    private readonly List<(MapCatch Found, float Away)> _points = [];
    private readonly List<Line> _lines = [];

    /// <param name="IsWhole">Whether it is an edge that is there, and not one that is only thought of.</param>
    private readonly record struct Line(CatchKind Kind, Vector3 From, Vector3 To, StableId Id, SolidElement? Element, string? Word, float Away, bool IsWhole);

    public MapView View => view;

    public MapCatch? Find(IMapContext context, IEnumerable<ICatchSource> sources)
    {
        var sink = new NearPointer(this);
        foreach (var item in near)
        {
            if (Counts(item))
            {
                CatchWalk.Visit(item, CornersOf(item), rounds, ref sink);
            }
        }

        if (options.From is { } from)
        {
            LeadFrom(from);
        }

        foreach (var source in sources)
        {
            source.Collect(context, this);
        }

        var lines = _lines.Count <= MostLines ? _lines : [.. _lines.OrderBy(line => line.Away).Take(MostLines)];
        Cross(lines);
        return Best(_points) ?? (options.PointsOnly ? null : BestLine(lines));
    }

    public void Point(CatchKind kind, Vector3 at, StableId id, string? word = null)
    {
        if (!IsLeftOut(id))
        {
            Take(new MapCatch(kind, at, at) { Id = id, Word = word });
        }
    }

    void ICatchCollector.Line(Vector3 from, Vector3 to, bool isEndless, StableId id, string? word)
    {
        if (IsLeftOut(id))
        {
            return;
        }

        if (isEndless && Vector3.Normalize(to - from) is var way && float.IsFinite(way.X))
        {
            // From the place that is nearest to the mouse. From far away a float would be out by centimetres.
            var middle = from + way * Vector3.Dot(Nearest(from, way) - from, way);
            (from, to) = (middle - way * Endless, middle + way * Endless);
        }

        TakeLine(CatchKind.Guide, from, to, id, null, word, false);
    }

    public void Plane(Vector3 point, Vector3 normal, StableId id, string? word = null)
    {
        if (IsLeftOut(id))
        {
            return;
        }

        if (view.IsFlat)
        {
            var way = Vector3.Cross(normal, view.Forward);
            if (way.Length() > 1e-4f && Math.Abs(Vector3.Dot(normal, view.Forward)) < 1e-4f)
            {
                ((ICatchCollector)this).Line(point, point + way, true, id, word);
            }

            return;
        }

        // Where the edges near the mouse go through it.
        foreach (var line in _lines.Where(line => line.IsWhole).ToList())
        {
            if (Through(line.From, line.To, point, normal) is { } at)
            {
                Take(new MapCatch(CatchKind.Crossing, at, at) { Id = line.Id, Element = line.Element, Line = (line.From, line.To), Word = word });
            }
        }

        // And where it goes through the plane that is drawn on.
        if (options.Plane is var (on, across) && Vector3.Cross(normal, across) is var along && along.Length() > 1e-4f)
        {
            along = Vector3.Normalize(along);
            var towards = Vector3.Normalize(Vector3.Cross(across, along));
            var away = Vector3.Dot(towards, normal);
            var start = on + towards * (Vector3.Dot(point - on, normal) / away);
            ((ICatchCollector)this).Line(start, start + along, true, id, word);
        }
    }

    // What a hand is moving would catch itself wherever it is.
    private bool IsLeftOut(StableId id)
    {
        return _except?.Contains(id) == true;
    }

    private bool Counts(SceneObject item)
    {
        return item is { HasGeometry: true, IsHidden: false } && (_except == null || !scene.IsIn(item, _except));
    }

    private Func<int, bool>? CornersOf(SceneObject item)
    {
        return options.ExceptCorners is var (block, corners) && block == item.Id ? id => !corners.Contains(id) : null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Collecting
    // ---------------------------------------------------------------------------------------------------------

    private void Take(MapCatch found)
    {
        if (view.Section is { } section && section.To(found.At) > ViewSection.Slack || !view.TryToScreen(found.At, out var at))
        {
            return;
        }

        var away = Vector2.Distance(at, pointer);
        if (away <= PointReach && Allowed(found.At) is { } point)
        {
            _points.Add((found with { Point = point }, away));
        }
    }

    private void TakeLine(CatchKind kind, Vector3 from, Vector3 to, StableId id, SolidElement? element, string? word, bool isWhole)
    {
        var (a, b) = (from, to);
        if (!view.ClipToFront(ref a, ref b) || view.Section?.Clip(ref a, ref b) == false || !view.TryToScreen(a, out var start) || !view.TryToScreen(b, out var end))
        {
            return;
        }

        var away = ScenePicker.Distance(pointer, start, end);
        if (away <= PointReach)
        {
            _lines.Add(new Line(kind, a, b, id, element, word, away, isWhole));
        }
    }

    /// <summary>The point that follows from a place for what is placed, or null when it cannot be there.</summary>
    private Vector3? Allowed(Vector3 at)
    {
        if (options.Line is var (origin, direction))
        {
            var on = origin + direction * (Vector3.Dot(at - origin, direction) / direction.LengthSquared());
            return options.Near is { } hand && (!view.TryToScreen(on, out var there) || Vector2.Distance(there, view.ToScreen(hand)) > FarFromHand) ? null : on;
        }

        if (options.Plane is not var (point, normal))
        {
            return at;
        }

        var above = Vector3.Dot(at - point, normal);
        if (view.IsFlat)
        {
            var towards = Vector3.Dot(view.Forward, normal);
            return Math.Abs(towards) < 1e-4f ? null : at - view.Forward * (above / towards);
        }

        return Math.Abs(above) <= Same ? at - normal * above : null;
    }

    // The lines along and square to the edges at a point. Those along the axes are what the grid and the tools know already.
    private void LeadFrom(Vector3 from)
    {
        var at = new AtPoint(from);
        foreach (var item in near)
        {
            if (Counts(item))
            {
                CatchWalk.Visit(item, CornersOf(item), null, ref at);
            }
        }

        var normal = options.Plane?.Normal ?? (view.IsFlat ? view.Forward : null as Vector3?);
        foreach (var (one, other, id, element) in at.Edges.Take(MostLines))
        {
            var way = other - one;
            if (normal is { } up)
            {
                way -= up * (Vector3.Dot(way, up) / up.LengthSquared());
            }

            if (way.Length() < Same)
            {
                continue;
            }

            way = Vector3.Normalize(way);
            Lead(CatchKind.Along, way, id, element);
            if (normal is { } above)
            {
                Lead(CatchKind.Square, Vector3.Normalize(Vector3.Cross(above, way)), id, element);
            }
        }

        void Lead(CatchKind kind, Vector3 way, StableId id, SolidElement? element)
        {
            var isStraight = Math.Max(Math.Abs(way.X), Math.Max(Math.Abs(way.Y), Math.Abs(way.Z))) > 0.99999f;
            if (!isStraight && !_lines.Exists(line => line.Kind is CatchKind.Along or CatchKind.Square && Math.Abs(Vector3.Dot(Vector3.Normalize(line.To - line.From), way)) > 0.99999f))
            {
                TakeLine(kind, from - way * Endless, from + way * Endless, id, element, null, false);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Lines
    // ---------------------------------------------------------------------------------------------------------

    private void Cross(List<Line> lines)
    {
        if (options.Plane is var (point, normal) && !view.IsFlat)
        {
            foreach (var line in lines)
            {
                if (line.IsWhole && Through(line.From, line.To, point, normal) is { } at)
                {
                    Take(new MapCatch(CatchKind.Crossing, at, at) { Id = line.Id, Element = line.Element, Line = (line.From, line.To) });
                }
            }
        }

        for (var i = 0; i < lines.Count; i++)
        {
            for (var j = i + 1; j < lines.Count; j++)
            {
                var (one, other) = (lines[i], lines[j]);
                if (Crossing(one, other) is { } at)
                {
                    var of = one.IsWhole ? one : other;
                    Take(new MapCatch(CatchKind.Crossing, at, at) { Id = of.Id, Element = of.Element, Line = (of.From, of.To), Word = one.Word ?? other.Word });
                }
            }
        }
    }

    private Vector3? Crossing(Line one, Line other)
    {
        var (a, b, between) = (one.To - one.From, other.To - other.From, other.From - one.From);
        if (view.IsFlat)
        {
            // As seen from here. In the depth it is on the one that is nearer to the viewer.
            var (ax, ay, bx, by) = (Vector3.Dot(a, view.Right), Vector3.Dot(a, view.Up), Vector3.Dot(b, view.Right), Vector3.Dot(b, view.Up));
            var (x, y) = (Vector3.Dot(between, view.Right), Vector3.Dot(between, view.Up));
            var turn = ax * (double)by - ay * (double)bx;
            if (Math.Abs(turn) < 1e-4 * Math.Sqrt((ax * (double)ax + ay * (double)ay) * (bx * (double)bx + by * (double)by)) || turn == 0)
            {
                return null;
            }

            var (s, t) = ((x * (double)by - y * (double)bx) / turn, (x * (double)ay - y * (double)ax) / turn);
            if (s is < 0 or > 1 || t is < 0 or > 1 || IsCorner(s, t))
            {
                return null;
            }

            var (first, second) = (one.From + a * (float)s, other.From + b * (float)t);
            return Vector3.Dot(first, view.Forward) <= Vector3.Dot(second, view.Forward) ? first : second;
        }

        var (aa, bb, ab) = ((double)a.LengthSquared(), (double)b.LengthSquared(), (double)Vector3.Dot(a, b));
        var under = aa * bb - ab * ab;
        if (under < 1e-8 * aa * bb || under <= 0)
        {
            return null;
        }

        var (ad, bd) = ((double)Vector3.Dot(a, between), (double)Vector3.Dot(b, between));
        var (u, v) = ((ad * bb - bd * ab) / under, (ad * ab - bd * aa) / under);
        if (u is < 0 or > 1 || v is < 0 or > 1 || IsCorner(u, v))
        {
            return null;
        }

        var (p, q) = (one.From + a * (float)u, other.From + b * (float)v);
        // Lines without an end come from far away, and are less exact.
        return Vector3.Distance(p, q) <= Same * (one.IsWhole && other.IsWhole ? 1 : 3) ? one.IsWhole ? p : q : null;

        // Where two edges end together is a corner, which is known, or a place on something round, which is none.
        bool IsCorner(double onOne, double onOther)
        {
            return one.IsWhole && other.IsWhole && onOne is < 1e-4 or > 0.9999 && onOther is < 1e-4 or > 0.9999;
        }
    }

    private static Vector3? Through(Vector3 from, Vector3 to, Vector3 point, Vector3 normal)
    {
        var (a, b) = (Vector3.Dot(from - point, normal), Vector3.Dot(to - point, normal));
        return Math.Abs(a - b) > Same && ((a <= 0 && b >= 0) || (a >= 0 && b <= 0)) ? Vector3.Lerp(from, to, a / (a - b)) : null;
    }

    private MapCatch? BestLine(List<Line> lines)
    {
        var found = new List<(MapCatch Found, float Away)>();
        foreach (var line in lines.Where(line => line.Away <= LineReach))
        {
            // With one direction only, a line says how far when it is square to that. Any other is somewhere else at every place.
            if (options.Line is var (_, only) && Math.Abs(Vector3.Dot(Vector3.Normalize(line.To - line.From), Vector3.Normalize(only))) > 1e-3f)
            {
                continue;
            }

            var at = OnLine(line);
            if (Allowed(at) is { } point)
            {
                found.Add((new MapCatch(line.Kind, at, point) { Id = line.Id, Element = line.Element, Line = (line.From, line.To), Word = line.Word }, line.Away));
            }
        }

        return Best(found);
    }

    /// <summary>The place on a line that is nearest to the mouse. The grid still says where along it, as long as that is on the line.</summary>
    private Vector3 OnLine(Line line)
    {
        var way = line.To - line.From;
        var length = way.Length();
        way /= Math.Max(length, 1e-9f);
        var place = Math.Clamp(Vector3.Dot(Nearest(line.From, way) - line.From, way), 0, length);
        var at = line.From + way * place;
        if (step <= 0)
        {
            return at;
        }

        var axis = Math.Abs(way.X) >= Math.Abs(way.Y) && Math.Abs(way.X) >= Math.Abs(way.Z) ? 0 : Math.Abs(way.Y) >= Math.Abs(way.Z) ? 1 : 2;
        var snapped = place + (MathF.Round(at[axis] / step) * step - at[axis]) / way[axis];
        return snapped >= 0 && snapped <= length ? line.From + way * snapped : at;
    }

    // The place on an endless line that is nearest to what is under the mouse.
    private Vector3 Nearest(Vector3 from, Vector3 way)
    {
        var (origin, direction) = view.IsFlat ? (view.ToWorld(pointer), view.Forward) : (_ray.Origin, _ray.Direction);
        var (between, towards) = (from - origin, Vector3.Dot(way, direction));
        var under = 1 - towards * towards;
        return under < 1e-9f ? from : from + way * ((towards * Vector3.Dot(direction, between) - Vector3.Dot(way, between)) / under);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Choosing
    // ---------------------------------------------------------------------------------------------------------

    private MapCatch? Best(List<(MapCatch Found, float Away)> all)
    {
        for (var tries = 0; tries < MostHidden && all.Count > 0; tries++)
        {
            var nearest = all.Min(one => one.Away) + Tie;
            var best = all.Where(one => one.Away <= nearest).MinBy(one => (OrderOf(one.Found.Kind), Depth(one.Found.At), one.Away));
            if (best.Found.Kind is CatchKind.Along or CatchKind.Square or CatchKind.Guide || ScenePicker.IsSeen(scene, view, best.Found.At, Counts))
            {
                return best.Found;
            }

            all.Remove(best);
        }

        return null;
    }

    private float Depth(Vector3 at)
    {
        return MathF.Round(view.IsFlat ? Vector3.Dot(at, view.Forward) : Vector3.Distance(at, view.Camera.Position), 3);
    }

    // What says more comes first when two are at the same place.
    private static int OrderOf(CatchKind kind)
    {
        return kind switch
        {
            CatchKind.Corner => 0,
            CatchKind.Middle or CatchKind.Center => 1,
            CatchKind.Crossing => 2,
            CatchKind.Edge => 3,
            _ => 4
        };
    }

    private struct NearPointer(CatchFinder finder) : ICatchSink
    {
        public readonly bool Meets(Vector3 center, float radius)
        {
            var (origin, direction) = (finder._ray.Origin, finder._ray.Direction);
            if (finder.View.IsFlat)
            {
                origin = finder.View.ToWorld(finder.PointerAt);
            }

            var to = center - origin;
            var depth = Vector3.Dot(to, direction);
            if (!finder.View.IsFlat && depth < -radius)
            {
                return false;
            }

            var reach = radius + PointReach * 1.5f * finder.View.MetresPerPoint(finder.View.IsFlat ? center : center + finder.View.Forward * radius);
            return to.LengthSquared() - depth * depth <= reach * reach;
        }

        public readonly void Point(CatchKind kind, Vector3 at, StableId id, SolidElement? element, float radius, Vector3 direction)
        {
            finder.Take(new MapCatch(kind, at, at) { Id = id, Element = element, Radius = radius, Direction = direction });
        }

        public readonly void Edge(Vector3 from, Vector3 to, StableId id, SolidElement? element, bool hasMiddle)
        {
            finder.TakeLine(CatchKind.Edge, from, to, id, element, null, true);
            if (hasMiddle)
            {
                var middle = (from + to) * 0.5f;
                finder.Take(new MapCatch(CatchKind.Middle, middle, middle) { Id = id, Element = element, Line = (from, to) });
            }
        }
    }

    private Vector2 PointerAt => pointer;

    /// <summary>Collects the edges that go through a point.</summary>
    private struct AtPoint(Vector3 point) : ICatchSink
    {
        public List<(Vector3 From, Vector3 To, StableId Id, SolidElement? Element)> Edges { get; } = [];

        public readonly bool Meets(Vector3 center, float radius)
        {
            return Vector3.Distance(center, point) <= radius + Same;
        }

        public readonly void Point(CatchKind kind, Vector3 at, StableId id, SolidElement? element, float radius, Vector3 direction)
        {
        }

        public readonly void Edge(Vector3 from, Vector3 to, StableId id, SolidElement? element, bool hasMiddle)
        {
            var way = to - from;
            var along = Math.Clamp(Vector3.Dot(point - from, way) / Math.Max(way.LengthSquared(), 1e-12f), 0, 1);
            if (Vector3.Distance(from + way * along, point) <= Same)
            {
                Edges.Add((from, to, id, element));
            }
        }
    }
}
