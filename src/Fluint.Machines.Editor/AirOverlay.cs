//
// AirOverlay.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>Shows what the air does while a level runs: arrows, tinted faces and lines of smoke, as <see cref="MapState.Air" /> says. When all are off it asks nobody.</summary>
/// <remarks>Arrows and colours are the very pushes that move the things. The smoke is an estimate from them, see <see cref="SmokeLines" />.</remarks>
public sealed class AirOverlay(IMachines? machines = null, ILooseThings? loose = null) : IMapOverlay
{
    // Around so many things there is smoke. Around the strongest pushed, because around a heap one would see nothing.
    private const int MostSmoke = 3;

    // In points: the longest arrow, and what is too short to be one.
    private const float Longest = 64, Shortest = 3;

    // The arrows and colours keep their scale for a while when the push gets less, in parts for each second.
    private const double Fades = 0.35;

    // A face is tinted fully when it feels so many times what they feel on average.
    private const double Strong = 2.5;

    private readonly List<AirTouch> _raw = [];
    private readonly List<AirTouch> _touches = [];
    private readonly List<(MotionId Of, int From, int Count, double Push)> _things = [];
    private readonly List<SmokeLines> _smoke = [];
    private (LevelDocument? Document, long Revision, double Time, AirMarks Marks) _seen;
    private (double Push, double Pressure) _most;
    private double _gone;

    public void Update(IMapContext context)
    {
        var (document, marks) = (context.Document, context.State.Air);
        var motion = document.Motion;
        if (marks == AirMarks.None || motion.State == MotionState.Stopped || document.Air is not { } air)
        {
            if (_seen.Document != null)
            {
                Forget();
            }

            return;
        }

        var now = (document, document.Revision, motion.Time, marks);
        if (_seen == now)
        {
            return;
        }

        if (_seen.Document != document || motion.Time < _seen.Time)
        {
            Forget();
        }

        var passed = _seen.Document == null ? 0 : motion.Time - _seen.Time;
        _seen = now;
        _raw.Clear();
        machines?.AirOn(document, _raw);
        loose?.AirOn(document, _raw);
        Gather();
        var fade = Math.Exp(-Fades * passed);
        _most = (_most.Push * fade, _most.Pressure * fade);
        var (strongest, pressed, area) = (0.0, 0.0, 0.0);
        foreach (var touch in _touches)
        {
            var size = AreaOf(touch);
            (strongest, pressed, area) = (Math.Max(strongest, touch.Push.Length), pressed + Math.Abs(PressureOf(touch)) * size, area + size);
        }

        // Colours go by what most of the faces feel. By the strongest one, the blades of a propeller would leave nothing for the wings.
        _most = (Math.Max(_most.Push, strongest), Math.Max(_most.Pressure, area > 0 ? pressed / area * Strong : 0));

        _smoke.Clear();
        if ((marks & AirMarks.Smoke) != 0)
        {
            foreach (var (_, from, count, _) in _things.OrderByDescending(thing => thing.Push).Take(MostSmoke))
            {
                var lines = new SmokeLines();
                lines.Make(CollectionsMarshal.AsSpan(_touches).Slice(from, count), air.Density);
                if (lines.All.Count > 0)
                {
                    _smoke.Add(lines);
                }
            }

            // How far the smoke has gone since the beginning, in lengths of a line, so that it never jumps when something gets faster.
            _gone += _smoke.Count > 0 ? passed * _smoke[0].Speed / _smoke[0].Length : 0;
        }
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (_seen.Document != context.Document || _touches.Count == 0)
        {
            return;
        }

        if ((_seen.Marks & AirMarks.Colours) != 0)
        {
            DrawColours(painter);
        }

        if ((_seen.Marks & AirMarks.Smoke) != 0)
        {
            DrawSmoke(painter);
        }

        if ((_seen.Marks & AirMarks.Arrows) != 0)
        {
            DrawArrows(painter);
        }
    }

    private void Forget()
    {
        _raw.Clear();
        _touches.Clear();
        _things.Clear();
        _smoke.Clear();
        (_seen, _most, _gone) = (default, default, 0);
    }

    // By thing, one after the other.
    private void Gather()
    {
        _touches.Clear();
        _things.Clear();
        foreach (var group in _raw.GroupBy(touch => touch.Of))
        {
            var from = _touches.Count;
            _touches.AddRange(group);
            _things.Add((group.Key, from, _touches.Count - from, group.Sum(touch => touch.Push.Length)));
        }
    }

    private static double AreaOf(in AirTouch touch)
    {
        return 4 * Double3.Cross(touch.Along, touch.Across).Length;
    }

    // How hard the face itself is pulled out, or pushed in when it is less than 0.
    private static double PressureOf(in AirTouch touch)
    {
        var area = AreaOf(touch);
        return area > 1e-9 ? Double3.Dot(touch.Push, touch.Normal) / area : 0;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Arrows
    // ---------------------------------------------------------------------------------------------------------

    private void DrawArrows(IMapPainter painter)
    {
        // Below a millionth of a newton there is nothing to see.
        var scale = Longest / Math.Max(_most.Push, 1e-6);
        foreach (var touch in _touches)
        {
            var strong = touch.Push.Length;
            if (strong * scale < Shortest)
            {
                continue;
            }

            var from = touch.At.ToVector3();
            var to = (touch.At + touch.Push * (scale * painter.View.MetresPerPoint(from))).ToVector3();
            if (!painter.View.TryToScreen(from, out var start) || !painter.View.TryToScreen(to, out var end))
            {
                continue;
            }

            // What only holds it back, or carries, turns and pulls it.
            var isBack = Double3.Dot(touch.Push, touch.Flow) > 0.7 * strong * touch.Flow.Length;
            CanvasColor color = isBack ? ThemeColor.Warning : ThemeColor.Accent;
            var (way, length) = (end - start, Vector2.Distance(start, end));
            if (length < 1)
            {
                continue;
            }

            way /= length;
            var tip = Math.Min(7, length * 0.6f);
            var aside = new Vector2(-way.Y, way.X) * (tip * 0.45f);
            painter.Line(start, end - way * tip, color, 1.75f);
            painter.Triangle(end, end - way * tip + aside, end - way * tip - aside, color);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Colours
    // ---------------------------------------------------------------------------------------------------------

    private void DrawColours(IMapPainter painter)
    {
        var most = Math.Max(_most.Pressure, 1e-6);
        Span<Vector2> corners = stackalloc Vector2[4];
        foreach (var touch in _touches.Where(touch => LooksAt(painter.View, touch)).OrderByDescending(touch => DepthOf(painter.View, touch.At.ToVector3())))
        {
            var pressure = Math.Clamp(PressureOf(touch) / most, -1, 1);
            if (Math.Abs(pressure) < 0.02 || !Corners(painter.View, touch, corners))
            {
                continue;
            }

            painter.Area(corners, (CanvasColor)(pressure > 0 ? ThemeColor.Accent : ThemeColor.Warning) with { Opacity = (float)(0.85 * Math.Sqrt(Math.Abs(pressure))) });
        }
    }

    private static bool LooksAt(MapView view, in AirTouch touch)
    {
        var at = touch.At.ToVector3();
        var towards = view.IsFlat ? -view.Forward : view.Camera.Position - at;
        return Vector3.Dot(touch.Normal.ToVector3(), towards) > 0;
    }

    private static float DepthOf(MapView view, Vector3 at)
    {
        return Vector3.Dot(at - view.Camera.Position, view.Forward);
    }

    private static bool Corners(MapView view, in AirTouch touch, Span<Vector2> corners)
    {
        return view.TryToScreen((touch.At - touch.Along - touch.Across).ToVector3(), out corners[0]) && view.TryToScreen((touch.At + touch.Along - touch.Across).ToVector3(), out corners[1])
            && view.TryToScreen((touch.At + touch.Along + touch.Across).ToVector3(), out corners[2]) && view.TryToScreen((touch.At - touch.Along + touch.Across).ToVector3(), out corners[3]);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Smoke
    // ---------------------------------------------------------------------------------------------------------

    private void DrawSmoke(IMapPainter painter)
    {
        // What is behind a face is only just there.
        var faces = new List<(Vector2[] Corners, float Depth)>();
        foreach (var touch in _touches)
        {
            var corners = new Vector2[4];
            if (LooksAt(painter.View, touch) && Corners(painter.View, touch, corners))
            {
                faces.Add((corners, DepthOf(painter.View, touch.At.ToVector3())));
            }
        }

        foreach (var lines in _smoke)
        {
            var points = CollectionsMarshal.AsSpan(lines.All);
            for (var first = 0; first < points.Length; first += SmokeLines.Points)
            {
                var line = points.Slice(first, SmokeLines.Points);
                for (var i = 0; i + 1 < line.Length; i++)
                {
                    if (!painter.View.TryToScreen(line[i].At, out var from) || !painter.View.TryToScreen(line[i + 1].At, out var to))
                    {
                        continue;
                    }

                    // Puffs that go along with the air, and thin smoke between them. No two lines are the same.
                    var part = i / (double)(line.Length - 1);
                    var puff = part * 3 - _gone * 3 + first * 0.37;
                    puff -= Math.Floor(puff);
                    var fades = Math.Min(1, part * 6) * (1 - part * part);
                    var opacity = (float)((0.25 + 0.65 * puff * puff * puff) * fades);
                    var middle = (from + to) / 2;
                    var depth = DepthOf(painter.View, (line[i].At + line[i + 1].At) / 2);
                    opacity *= faces.Exists(face => face.Depth < depth && IsIn(face.Corners, middle)) ? 0.12f : 1;
                    CanvasColor color = line[i].Turned > 0.07f ? ThemeColor.Accent : ThemeColor.Text;
                    painter.Line(from, to, color with { Opacity = opacity }, 1.2f + (float)puff);
                }
            }
        }
    }

    private static bool IsIn(Vector2[] corners, Vector2 point)
    {
        var (left, right) = (false, false);
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
            var turn = (b.X - a.X) * (point.Y - a.Y) - (b.Y - a.Y) * (point.X - a.X);
            left |= turn > 0;
            right |= turn < 0;
        }

        return !(left && right);
    }
}
