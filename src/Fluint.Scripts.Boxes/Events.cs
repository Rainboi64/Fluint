//
// Events.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Where scripts begin.</summary>
public sealed class Events : IScriptBoxes
{
    private const string Seconds = "How many seconds from one time to the next. 0 is the beat of the script.";

    // As often as time in a run can tell apart.
    private const double Shortest = 0.000001;

    [ScriptEvent("start", "Once, when the script starts.", Title = "At the start")]
    public static double? Start(ScriptClock clock)
    {
        return clock.Once;
    }

    [ScriptEvent("beat", "Again and again.", Repeats = true, Title = "Each beat")]
    public static double? Beat(ScriptClock clock, [Value(Seconds, Min = 0, Unit = "s")] double every = 0)
    {
        return Again(clock, every);
    }

    [ScriptEvent("every-cell-at-start", "Once for every cell of the grid, when the script starts.", Each = ScriptEach.Cell, Title = "Every cell, at the start")]
    public static double? EveryCellAtStart(ScriptClock clock)
    {
        return clock.Once;
    }

    [ScriptEvent("every-cell", "Again and again for every cell of the grid. All of them see what was before, and change together.", Each = ScriptEach.Cell, Repeats = true, Title = "Every cell, each beat")]
    public static double? EveryCell(ScriptClock clock, [Value(Seconds, Min = 0, Unit = "s")] double every = 0)
    {
        return Again(clock, every);
    }

    [ScriptEvent("every-block-at-start", "Once for every object of the level, when the script starts.", Each = ScriptEach.Block, Title = "Every block, at the start")]
    public static double? EveryBlockAtStart(ScriptClock clock)
    {
        return clock.Once;
    }

    [ScriptEvent("every-block", "Again and again for every object of the level. All of them see what was before, and change together.", Each = ScriptEach.Block, Repeats = true, Title = "Every block, each beat")]
    public static double? EveryBlock(ScriptClock clock, [Value(Seconds, Min = 0, Unit = "s")] double every = 0)
    {
        return Again(clock, every);
    }

    [ScriptEvent("grow-from-point", "Grows a living thing from one point. The place is on what it grows on, and upright.", Grows = [StrokeKind.Point], Gives = nameof(PlaceOf))]
    public static double? GrowFromPoint(ScriptClock clock)
    {
        return clock.Once;
    }

    [ScriptEvent("grow-from-line", "Grows a living thing from a line. It gives the points of the line.", Grows = [StrokeKind.Line], Gives = nameof(PointsOf))]
    public static double? GrowFromLine(ScriptClock clock)
    {
        return clock.Once;
    }

    [ScriptEvent("grow-from-area", "Grows a living thing from an area. It gives the corners.", Grows = [StrokeKind.Area], Gives = nameof(PointsOf))]
    public static double? GrowFromArea(ScriptClock clock)
    {
        return clock.Once;
    }

    [ScriptEvent("grow-from-volume", "Grows a living thing from an area with a height. It gives the corners at the bottom, and the height.", Grows = [StrokeKind.Volume], Gives = nameof(VolumeOf))]
    public static double? GrowFromVolume(ScriptClock clock)
    {
        return clock.Once;
    }

    public static Pose PlaceOf(IScript script)
    {
        return Pose.At(OnGround(script, Vector3.Zero));
    }

    public static (ScriptList<Pose> Points, int Count) PointsOf(IScript script)
    {
        var points = new ScriptList<Pose>([.. (script.GrownFrom ?? GrownFrom.Point).Points.Select(point => Pose.At(OnGround(script, point)))]);
        return (points, points.Count);
    }

    public static (ScriptList<Pose> Points, int Count, double Height) VolumeOf(IScript script)
    {
        var (points, count) = PointsOf(script);
        return (points, count, script.GrownFrom?.Height ?? 0);
    }

    private static Vector3 OnGround(IScript script, Vector3 point)
    {
        return script.On(point, new Vector3(0, 1, 0))?.Position ?? point;
    }

    private static double? Again(ScriptClock clock, double every)
    {
        return clock.Every(every >= Shortest ? every : clock.Beat);
    }
}
