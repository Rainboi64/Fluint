//
// StepTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times each step of a level that runs, without drawing it: a line for each second of its own clock. It runs once before, because .NET is still translating then.</summary>
internal static class StepTimes
{
    public static void Run(string backend, string operations, string name, int seconds, string? then = null, string? numbers = null, string? project = null)
    {
        using var lab = new Lab(backend, project);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        lab.Do(operations);
        if (then != null)
        {
            lab.Do(then);
        }

        var (runner, report) = (lab.Get<ILevelRunner>(), lab.Get<IMachines>().Inspect(lab.Document));
        Console.WriteLine($"{name}: {report.Parts} moving parts in machines, {report.Free} machines are free, {lab.Get<ILooseThings>().Inspect(lab.Document).Things} loose things"
#if DEBUG
                          + ", debug build"
#endif
        );
        runner.RunTo(lab.Document, seconds);
        runner.Stop(lab.Document);
        runner.RunTo(lab.Document, 0);
        var (step, all) = (0, new List<double>());
        using var file = numbers == null ? null : new StreamWriter(numbers);
        for (var second = 1; second <= seconds; second++)
        {
            var times = new List<double>();
            for (var i = 0; i < 120; i++)
            {
                var start = Stopwatch.GetTimestamp();
                runner.RunTo(lab.Document, ++step * LevelMotion.TimeStep);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Write(file, lab.Document.Motion);
            }

            all.AddRange(times);
            Console.WriteLine($"  second {second,3}: {Say(times)}");
        }

        Console.WriteLine($"  all       : {Say(all)}");
    }

    /// <summary>Wagons with a motor on a flat floor, and a heap of loose blocks in front of the first.</summary>
    public static string Wagons(int count, int crates)
    {
        var text = new StringBuilder("""[{"op": "create_box", "name": "floor", "min": [-100, -1, -100], "max": [100, 0, 100]}""");
        for (var i = 0; i < count; i++)
        {
            var z = i * 3;
            Add($$"""{"op": "create_box", "name": "wagon-{{i}}", "min": [-0.8, 0.25, {{z - 0.35}}], "max": [0.8, 0.45, {{z + 0.35}}]}""");
            for (var k = 0; k < 4; k++)
            {
                var (x, side) = (k % 2 == 0 ? -0.55 : 0.55, z + (k < 2 ? -0.45 : 0.45));
                Add($$"""{"op": "create_cylinder", "name": "wheel-{{i}}-{{k}}", "min": [{{x - 0.25}}, 0, {{side - 0.06}}], "max": [{{x + 0.25}}, 0.5, {{side + 0.06}}], "axis": "z", "sides": 32}""");
                Add($$"""{"op": "create_joint", "kind": "hinge", "name": "axle-{{i}}-{{k}}", "part": "wheel-{{i}}-{{k}}", "on": "wagon-{{i}}", "at": [{{x}}, 0.25, {{side}}], "axis": [0, 0, 1]{{(k % 2 == 0 ? ", \"speed\": -200, \"strongest\": 100" : "")}}}""");
            }

            Add($$"""{"op": "set_loose", "objects": ["wagon-{{i}}"]}""");
        }

        for (var i = 0; i < crates; i++)
        {
            var (x, y, z) = (4 + i % 3 * 0.42, i / 15 * 0.41, -0.85 + i / 3 % 5 * 0.42);
            Add($$"""{"op": "create_box", "name": "crate-{{i}}", "min": [{{x}}, {{y}}, {{z}}], "max": [{{x + 0.4}}, {{y + 0.4}}, {{z + 0.4}}]}, {"op": "set_loose", "objects": ["crate-{{i}}"]}""");
        }

        return text.Append(']').ToString();

        void Add(FormattableString operation)
        {
            text.Append(", ").Append(operation.ToString(CultureInfo.InvariantCulture));
        }
    }

    // All digits of what each joint and each moving part does, to compare two builds.
    private static void Write(StreamWriter? file, LevelMotion motion)
    {
        if (file == null)
        {
            return;
        }

        foreach (var joint in motion.Joints.Values)
        {
            file.Write(FormattableString.Invariant($"{joint.Value:R} {joint.Rate:R} {joint.Forces?.Load ?? 0:R} "));
        }

        foreach (var part in motion.Parts)
        {
            file.Write(FormattableString.Invariant($"{part.Motion.Shift.X:R} {part.Motion.Shift.Y:R} {part.Motion.Shift.Z:R} "));
        }

        file.WriteLine();
    }

    private static string Say(List<double> times)
    {
        var sorted = times.Order().ToList();
        return $"{times.Average(),7:0.000} ms a step, middle {sorted[sorted.Count / 2],7:0.000}, 95 % {sorted[sorted.Count * 95 / 100],7:0.000}, longest {sorted[^1],7:0.000}";
    }
}
