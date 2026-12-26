//
// Events.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Where scripts begin.</summary>
public sealed class Events : IScriptBoxes
{
    /// <summary>What people look for who want something to happen with keys.</summary>
    public const string Keyboard = "press input keyboard button hold drive control W A S D Q E Space Up Down Left Right Shift arrow";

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

    [ScriptEvent("every-cell", "Again and again for every cell of the grid. All of them see what was before, and change together.", Each = ScriptEach.Cell, Repeats = true, Near = "near", Title = "Every cell, each beat")]
    public static double? EveryCell(ScriptClock clock, [Value(Seconds, Min = 0, Unit = "s")] double every = 0,
        [Value("Only for cells in which this variable is something, and for those beside one. Something is any number but 0, or true. What is empty then costs nothing.")] ScriptCells<double>? near = null)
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

    [ScriptEvent("when", "When something becomes true that was not. It looks before every beat.", When = ScriptWhen.Change, Repeats = true)]
    public static bool When([Value("What has to be so: a wire from a comparison, for example.")] bool @is)
    {
        return @is;
    }

    [ScriptEvent("after", "At the end of every moment in which the script did something. It sees what is new.", When = ScriptWhen.After, Repeats = true)]
    public static bool After()
    {
        return true;
    }

    [ScriptEvent("told", "When a script says something, see \"tell\".", When = ScriptWhen.Signal, On = ScriptSignal.Told, Repeats = true, Gives = nameof(NewsOf))]
    public static bool Told(ScriptSignal signal, [Value("Which message. Empty for every one.")] string message = "")
    {
        return message.Length == 0 || message == signal.Text;
    }

    [ScriptEvent("touched", "When something touches the object that the script is on. It needs a module that notices.", When = ScriptWhen.Signal, On = ScriptSignal.Touched, Repeats = true, Gives = nameof(TouchOf))]
    public static bool Touched(ScriptSignal signal, [Value("Only when it hits at least this hard, in metres in a second.", Min = 0)] double hard = 0)
    {
        return signal.Number >= hard;
    }

    [ScriptEvent("held", "Again and again while the script is held as a brush.", When = ScriptWhen.Signal, On = ScriptSignal.Held, Repeats = true, Gives = nameof(BrushOf))]
    public static bool Held(ScriptSignal signal)
    {
        return true;
    }

    [ScriptEvent("every-step", "In every step of the level's clock, 120 times in a second. For what follows a key or something that moves, without waiting for the next beat.", When = ScriptWhen.Signal, On = ScriptSignal.Step,
        Repeats = true, Words = "tick update frame always")]
    public static bool EveryStep(ScriptSignal signal)
    {
        return true;
    }

    [ScriptEvent("key", "When a key goes down or up, in the very step in which it does. It hears keys as long as somebody has taken over what the script is on: with a click, or with \"take-over\".",
        When = ScriptWhen.Signal, On = ScriptSignal.Key, Repeats = true, Then = ["goes_down", "goes_up"], Way = nameof(WayOfKey), Words = Keyboard)]
    public static bool Key(ScriptSignal signal, [Value("Such as W, Space, Up or 1. Not Esc.")] [KeyName] string key = "Space")
    {
        return KeyNames.TryParse(key, out var known) && KeyNames.Of(known) == signal.Text;
    }

    public static int WayOfKey(IScript script)
    {
        return script.Signal is { Number: > 0 } ? 0 : 1;
    }

    [ScriptEvent("taken-over", "When somebody takes over what the script is on, or the machine that it belongs to. From then on it hears their keys.", When = ScriptWhen.Signal, On = ScriptSignal.TakenOver, Repeats = true,
        Words = "possess enter drive click keyboard input")]
    public static bool TakenOver(ScriptSignal signal)
    {
        return true;
    }

    [ScriptEvent("given-back", "When it is given back: with Esc, with \"give-back\", or because something else is taken over. The keys that were held have gone up.", When = ScriptWhen.Signal, On = ScriptSignal.GivenBack, Repeats = true,
        Words = "unpossess leave exit escape esc keyboard input")]
    public static bool GivenBack(ScriptSignal signal)
    {
        return true;
    }

    public static (ScriptBlock From, string Message, double Number, ScriptBlock About, Pose Place) NewsOf(IScript script)
    {
        return script.Signal is { } news ? (news.From, news.Text, news.Number, script.Find(news.About) == null ? ScriptBlock.None : news.About, news.Place) : (default, "", 0, default, Pose.Identity);
    }

    public static (ScriptBlock From, Pose Place, double Hard) TouchOf(IScript script)
    {
        return script.Signal is { } news ? (news.From, news.Place, news.Number) : default;
    }

    public static (Pose Place, double Size, double Strength) BrushOf(IScript script)
    {
        return script.Signal is { } news ? (news.Place, news.Size, news.Number) : default;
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
