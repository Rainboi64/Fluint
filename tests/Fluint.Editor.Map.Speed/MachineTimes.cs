//
// MachineTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times a level whose machines run: the machine itself, and what it costs to draw it.</summary>
internal static class MachineTimes
{
    private const float Scale = 2;
    private static readonly Vector2 Size = new(1600, 900);

    /// <param name="backend">Metal, GL33 or VK.</param>
    /// <param name="copies">So many of the sample engine. 0 for one train of gears instead.</param>
    /// <param name="gears">How long the train is.</param>
    /// <param name="lamps">So many lamps around it, whose shadows go along.</param>
    /// <param name="frames">How many frames per line.</param>
    public static void Run(string backend, int copies, int gears, int lamps, int frames)
    {
        using var lab = new Lab(backend);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        var clock = Stopwatch.StartNew();
        lab.Do(copies > 0 ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "machines", "engine.json")) : Train(gears));
        var across = (int)Math.Ceiling(Math.Sqrt(copies));
        for (var i = 1; i < copies; i++)
        {
            lab.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "duplicate", "objects": ["machine"], "offset": [{{i % across * 9}}, 0, {{i / across * 5}}]}"""));
        }

        var bounds = lab.Document.Bounds()!.Value;
        for (var i = 0; i < lamps; i++)
        {
            var (x, z) = (bounds.Min.X + bounds.Size.X * (i + 0.5f) / lamps, bounds.Max.Z + 1.5f);
            lab.Do(string.Create(CultureInfo.InvariantCulture, $$"""{"op": "create_entity", "name": "lamp-{{i}}", "class": "light", "position": [{{x}}, {{bounds.Max.Y + 1}}, {{z}}], "properties": {"intensity": 3} }"""));
        }

        Console.WriteLine($"{backend}, {(copies > 0 ? $"{copies} engines" : $"a train of {gears} gears")}, {lamps} lamps, built in {clock.Elapsed.TotalSeconds:0.0} s, {Size.X * Scale}x{Size.Y * Scale}"
#if DEBUG
                          + ", debug build"
#endif
        );
        var (machines, runner) = (lab.Get<IMachines>(), lab.Get<ILevelRunner>());
        clock.Restart();
        var report = machines.Inspect(lab.Document);
        Console.WriteLine($"  {report.Joints.Count} joints, {report.Parts} moving parts, {report.Freedom} independent movements, {report.Problems.Count} problems, looked at in {clock.Elapsed.TotalMilliseconds:0} ms");
        var box = lab.Document.Bounds()!.Value;
        var view = new MapView(LevelView.Perspective, new MapView(LevelView.Perspective, new LevelCamera(box.Center + new Vector3(10, 10, 14), box.Center, 50), Size).Framing(box), Size);
        lab.Draw(view, Scale);
        Time("another view, all at rest", i => lab.Draw(new MapView(LevelView.Perspective, view.Camera with { Zoom = 50 + i % 2 * 0.01f }, Size), Scale));
        clock.Restart();
        runner.RunTo(lab.Document, 1 / 60.0);
        lab.Draw(view, Scale);
        lab.Finish();
        Console.WriteLine($"  the first step and its picture {clock.Elapsed.TotalMilliseconds,9:0.0} ms");
        var (uploads, shapes) = (lab.Renderer.Geometry.Uploads, lab.Renderer.Geometry.Shapes.Boxes.Uploads);
        var step = 1;
        Time("two steps of 1/120 s", _ => runner.RunTo(lab.Document, ++step / 60.0), false);
        Time("two steps and the picture", _ =>
        {
            runner.RunTo(lab.Document, ++step / 60.0);
            lab.Draw(view, Scale);
        });
        Time("another view, paused", i => lab.Draw(new MapView(LevelView.Perspective, view.Camera with { Zoom = 50 + i % 2 * 0.01f }, Size), Scale));
        Console.WriteLine($"  sent again: {lab.Renderer.Geometry.Uploads - uploads} parts of the level, {lab.Renderer.Geometry.Shapes.Boxes.Uploads - shapes} shapes; only places: {lab.Renderer.Geometry.Moves} times");
        return;

        void Time(string name, Action<int> frame, bool isDrawn = true)
        {
            var (cpu, all) = (new List<double>(), new List<double>());
            for (var i = -5; i < frames; i++)
            {
                var start = Stopwatch.GetTimestamp();
                frame(i + 5);
                var own = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (isDrawn)
                {
                    lab.Finish();
                }

                if (i >= 0)
                {
                    cpu.Add(own);
                    all.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
            }

            cpu.Sort();
            all.Sort();
            Console.WriteLine($"  {name,-28} processor {cpu[cpu.Count / 2],8:0.00} ms (95%: {cpu[cpu.Count * 95 / 100],7:0.00}){(isDrawn ? $", with the card {all[all.Count / 2],8:0.00} ms" : "")}");
        }
    }

    // One motor turns the first, and each turns the next.
    private static string Train(int gears)
    {
        var text = new StringBuilder("[");
        for (var i = 0; i < gears; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $$"""
                {"op": "create_cylinder", "name": "gear-{{i}}", "min": [{{i - 0.45}}, 0, 0], "max": [{{i + 0.45}}, 0.9, 0.2], "axis": "z", "sides": 24},
                {"op": "create_joint", "kind": "hinge", "name": "turn-{{i}}", "part": "gear-{{i}}", "at": [{{i}}, 0.45, 0], "axis": [0, 0, 1]{{(i == 0 ? ", \"speed\": 60" : "")}}}{{(i + 1 < gears || i > 0 ? "," : "")}}
                """);
            if (i > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $$"""{"op": "create_joint", "kind": "gears", "name": "mesh-{{i}}", "part": "gear-{{i - 1}}", "on": "gear-{{i}}", "teeth": {{20 + i % 3}}, "on_teeth": {{20 + (i + 1) % 3}}}{{(i + 1 < gears ? "," : "")}}""");
            }
        }

        return text.Append(']').ToString();
    }
}
