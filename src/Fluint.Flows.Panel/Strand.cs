//
// Strand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.UI.Panels;

namespace Fluint.Flows.Panel;

/// <summary>A wire as it is drawn: a bent line to the right, or one that goes around below when it leads back.</summary>
internal sealed class Strand
{
    private const int Parts = 14;
    private const float LeastBend = 30;
    private const float LeastBack = 80;

    private Strand(string from, int output, string to, int input, FlowKind kind, (string From, string To) ends)
    {
        (FromBox, Output, ToBox, Input, Kind, Ends) = (from, output, to, input, kind, ends);
    }

    public string FromBox
    {
        get;
    }

    public int Output
    {
        get;
    }

    public string ToBox
    {
        get;
    }

    public int Input
    {
        get;
    }

    /// <summary>What goes through it, which gives it its colour.</summary>
    public FlowKind Kind
    {
        get;
    }

    /// <summary><c>box.port</c> of both ends.</summary>
    public (string From, string To) Ends
    {
        get;
    }

    public Vector2 Start
    {
        get;
        private set;
    }

    public Vector2 End
    {
        get;
        private set;
    }

    /// <summary>How far down it goes when it leads back, or null.</summary>
    public float? Low
    {
        get;
        private set;
    }

    public Vector2 Middle => Low is { } low ? new Vector2((Start.X + End.X) / 2, low) : (Start + End) / 2;

    public (Vector2 Min, Vector2 Max) Bounds => (new Vector2(Math.Min(Start.X, End.X) - LeastBend * 2, Math.Min(Start.Y, End.Y)),
        new Vector2(Math.Max(Start.X, End.X) + LeastBend * 2, Math.Max(Math.Max(Start.Y, End.Y), Low ?? float.MinValue)));

    public static List<Strand> Of(FlowDocument flow, IReadOnlyDictionary<string, FlowBoxShape> shapes)
    {
        var strands = new List<Strand>();
        foreach (var box in flow.Boxes)
        {
            var from = shapes[box.Name];
            foreach (var wire in box.Wires)
            {
                if (!shapes.TryGetValue(wire.To, out var to))
                {
                    continue; // A mistake in the file, which the box says.
                }

                var output = IndexOf(from.Outputs, wire.Port);
                strands.Add(new Strand(box.Name, output, wire.To, IndexOf(to.Inputs, wire.ToPort), from.Outputs[output].Kind, ($"{box.Name}.{wire.Port}", $"{wire.To}.{wire.ToPort}")));
            }
        }

        return strands;

        // Ports that no box has are added to the shape, so all are there.
        static int IndexOf(IReadOnlyList<FlowPort> ports, string name)
        {
            var index = 0;
            while (index < ports.Count - 1 && ports[index].Name != name)
            {
                index++;
            }

            return index;
        }
    }

    /// <summary>Finds the way of every wire between boxes that are at these places.</summary>
    public static void Route(IReadOnlyList<Strand> strands, IReadOnlyDictionary<string, FlowBoxShape> shapes, Func<string, Vector2> placeOf)
    {
        List<(Vector2 Min, Vector2 Max)>? boxes = null;
        var used = new List<(float Left, float Right, float Low)>();
        foreach (var strand in strands)
        {
            strand.Start = placeOf(strand.FromBox) + shapes[strand.FromBox].OutputAt(strand.Output);
            strand.End = placeOf(strand.ToBox) + shapes[strand.ToBox].InputAt(strand.Input);
            strand.Low = null;
            var (fromTop, toTop) = (placeOf(strand.FromBox).Y, placeOf(strand.ToBox).Y);
            var isApart = toTop > fromTop + shapes[strand.FromBox].Size.Y + 10 || fromTop > toTop + shapes[strand.ToBox].Size.Y + 10;
            // A little to the left is no way back when one box is below the other: the wire fits between them.
            if (strand.End.X > strand.Start.X - (isApart ? LeastBack : 10))
            {
                continue;
            }

            // Below everything that is in its way, and not on top of another one that leads back.
            boxes ??= [.. shapes.Select(shape => (placeOf(shape.Key), placeOf(shape.Key) + shape.Value.Size))];
            var (left, right) = (strand.End.X - LeastBend, strand.Start.X + LeastBend);
            var low = Math.Max(placeOf(strand.FromBox).Y + shapes[strand.FromBox].Size.Y, placeOf(strand.ToBox).Y + shapes[strand.ToBox].Size.Y) + 12;
            for (var moved = true; moved;)
            {
                moved = false;
                foreach (var (min, max) in boxes)
                {
                    if (min.X < right && max.X > left && low > min.Y - 8 && low < max.Y + 8)
                    {
                        (low, moved) = (max.Y + 12, true);
                    }
                }

                foreach (var other in used)
                {
                    if (other.Left < right && other.Right > left && Math.Abs(low - other.Low) < 5)
                    {
                        (low, moved) = (other.Low + 6, true);
                    }
                }
            }

            used.Add((left, right, low));
            strand.Low = low;
        }
    }

    /// <summary>Draws a line with the same bend from anywhere to anywhere.</summary>
    public static void Draw(ICanvas canvas, Vector2 start, Vector2 end, float? low, float scale, CanvasColor color, float width)
    {
        if (low is not { } bottom)
        {
            var bend = new Vector2(BendOf(start, end, scale), 0);
            canvas.Curve(start, start + bend, end - bend, end, color, width);
            return;
        }

        var turn = new Vector2(LeastBend * scale * 1.3f, 0);
        var (right, left) = (new Vector2(start.X, bottom), new Vector2(end.X, bottom));
        canvas.Curve(start, start + turn, right + turn, right, color, width);
        canvas.Line(right, left, color, width);
        canvas.Curve(left, left - turn, end - turn, end, color, width);
    }

    /// <summary>How far a point is from the wire.</summary>
    public float DistanceTo(Vector2 point)
    {
        if (Low is not { } low)
        {
            var bend = new Vector2(BendOf(Start, End, 1), 0);
            return Along(point, Start, Start + bend, End - bend, End);
        }

        var turn = new Vector2(LeastBend * 1.3f, 0);
        var (right, left) = (new Vector2(Start.X, low), new Vector2(End.X, low));
        return Math.Min(Between(point, left, right), Math.Min(Along(point, Start, Start + turn, right + turn, right), Along(point, left, left - turn, End - turn, End)));
    }

    private static float BendOf(Vector2 start, Vector2 end, float scale)
    {
        return Math.Clamp(Math.Abs(end.X - start.X) / 2, LeastBend * scale, 120 * scale);
    }

    private static float Along(Vector2 point, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var (least, before) = (float.MaxValue, a);
        for (var i = 1; i <= Parts; i++)
        {
            var next = ICanvas.PointOf(a, b, c, d, i / (float)Parts);
            (least, before) = (Math.Min(least, Between(point, before, next)), next);
        }

        return least;
    }

    private static float Between(Vector2 point, Vector2 from, Vector2 to)
    {
        var way = to - from;
        var part = way.LengthSquared() is > 0 and var length ? Math.Clamp(Vector2.Dot(point - from, way) / length, 0, 1) : 0;
        return (point - (from + way * part)).Length();
    }
}
