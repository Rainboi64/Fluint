//
// LooseTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Fluint.Layer.Configuration;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Tests;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times a heap of loose blocks: while it falls, and when it lies still.</summary>
internal static class LooseTimes
{
    private const float Scale = 2;
    private static readonly Vector2 Size = new(1600, 900);

    /// <param name="backend">Metal, GL33 or VK.</param>
    /// <param name="count">So many blocks.</param>
    /// <param name="most">When they are not still after so many seconds, it does not wait for them.</param>
    /// <param name="beside">A file with operations that build something next to them, such as a machine, or null.</param>
    /// <param name="project">A folder with the scripts of that, or null.</param>
    /// <param name="isMade">Whether a script makes the blocks when the level begins, and lets them fall.</param>
    /// <param name="isBegin">Only the first seconds, as fast as in the program and not as fast as possible: how long steps take while .NET is still translating.</param>
    public static void Run(string backend, int count, double most, string? beside = null, string? project = null, bool isMade = false, bool isBegin = false)
    {
        var limits = new PatientLimits();
        limits.Get<RunLimits>().LoosePieces = int.MaxValue;
        using var lab = new Lab(backend, project, services => services.AddInstance<IConfigurationManager>(limits));
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        if (isMade)
        {
            lab.Get<IVirtualFileSystem>().Write("scripts/heap.script", Encoding.UTF8.GetBytes(MadeHeap(count)));
        }

        lab.Do(isMade ? Ground(count, """, {"op": "add_script", "objects": ["ground"], "script": "heap"}]""") : Heap(count));
        if (beside != null)
        {
            lab.Do(File.ReadAllText(beside));
        }

        Console.WriteLine($"{backend}, {count} loose blocks{(isMade ? ", made by a script" : "")}"
#if DEBUG
                          + ", debug build"
#endif
        );
        var runner = lab.Get<ILevelRunner>();
        var loose = lab.Get<ILooseThings>();
        var box = lab.Document.Bounds()!.Value;
        var view = new MapView(LevelView.Perspective, new MapView(LevelView.Perspective, new LevelCamera(box.Center + new Vector3(10, 10, 14), box.Center, 50), Size).Framing(box), Size);
        lab.Draw(view, Scale);
        lab.Finish();
        if (isBegin)
        {
            Begin(lab, runner, most);
            return;
        }

        var clock = Stopwatch.StartNew();
        runner.RunTo(lab.Document, LevelMotion.TimeStep);
        lab.Draw(view, Scale);
        lab.Finish();
        Console.WriteLine($"  Play, with the first step and picture {clock.Elapsed.TotalMilliseconds,8:0.0} ms");
        var step = 1L;
        Time("in the air", 40);
        Until(1.5);
        Time("falling onto each other", 60);
        clock.Restart();
        while (loose.Inspect(lab.Document).Awake > 0 && step * LevelMotion.TimeStep < most)
        {
            Until(step * LevelMotion.TimeStep + 0.5);
        }

        var awake = loose.Inspect(lab.Document).Awake;
        Console.WriteLine($"  after {step * LevelMotion.TimeStep:0.0} s {awake} still move");
        Time(awake == 0 ? "lying still" : "nearly still", 60);
        return;

        void Until(double seconds)
        {
            step = (long)Math.Round(seconds / LevelMotion.TimeStep);
            runner.RunTo(lab.Document, seconds);
        }

        void Time(string name, int times)
        {
            var (steps, pictures, all) = (new List<double>(), new List<double>(), new List<double>());
            for (var i = 0; i < times; i++)
            {
                var start = Stopwatch.GetTimestamp();
                runner.RunTo(lab.Document, ++step * LevelMotion.TimeStep);
                steps.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                start = Stopwatch.GetTimestamp();
                lab.Draw(view, Scale);
                pictures.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                lab.Finish();
                all.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            Console.WriteLine($"  {name,-24} step {Middle(steps),8:0.000} ms (95%: {Late(steps),7:0.000}), picture {Middle(pictures),7:0.00} ms, with the card {Middle(all),7:0.00} ms, {loose.Inspect(lab.Document).Awake} awake");
        }
    }

    private static void Begin(Lab lab, ILevelRunner runner, double most)
    {
        var (clock, times, behind) = (Stopwatch.StartNew(), new List<double>(), 0.0);
        for (var step = 1; step * LevelMotion.TimeStep <= most; step++)
        {
            var due = step * LevelMotion.TimeStep + behind;
            while (clock.Elapsed.TotalSeconds < due)
            {
                Thread.SpinWait(100); // The processor becomes slower when it has nothing to do, and that is not what is measured here.
            }

            var start = Stopwatch.GetTimestamp();
            runner.RunTo(lab.Document, step * LevelMotion.TimeStep);
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            behind += Math.Max(0, clock.Elapsed.TotalSeconds - due - LevelMotion.TimeStep); // The program does not catch up either.
            if (step % 30 == 0)
            {
                Console.WriteLine($"  {step * LevelMotion.TimeStep,5:0.00} s, after {clock.Elapsed.TotalSeconds,5:0.00} s: step {Middle(times),7:0.00} ms (95%: {Late(times),7:0.00}, longest {times.Max(),7:0.00}), all {times.Sum(),6:0} ms");
                times.Clear();
            }
        }
    }

    private static double Middle(List<double> times)
    {
        return times.Order().ElementAt(times.Count / 2);
    }

    private static double Late(List<double> times)
    {
        return times.Order().ElementAt(times.Count * 95 / 100);
    }

    // Layers of boxes above each other, a little turned from layer to layer so that they do not land as a neat pile.
    private static string Heap(int count)
    {
        var across = Across(count);
        var half = across * 0.7f;
        var text = new StringBuilder(Ground(count, ""));
        for (var i = 0; i < count; i++)
        {
            var layer = i / (across * across);
            var (x, z) = (i % across * 0.7f - half * 0.5f + layer % 3 * 0.11f, i / across % across * 0.7f - half * 0.5f + layer % 2 * 0.17f);
            text.Append(CultureInfo.InvariantCulture, $$""", {"op": "create_box", "name": "b{{i}}", "group": "heap", "min": [{{x}}, {{layer * 0.7f + 0.5f}}, {{z}}], "max": [{{x + 0.4f}}, {{layer * 0.7f + 0.9f}}, {{z + 0.5f}}]}""");
        }

        return text.Append(""", {"op": "set_loose", "objects": ["heap"], "apart": true}]""").ToString();
    }

    private static int Across(int count)
    {
        return Math.Max(3, (int)Math.Ceiling(Math.Cbrt(count) * 1.2));
    }

    private static string Ground(int count, string more)
    {
        var half = Across(count) * 0.7f;
        return string.Create(CultureInfo.InvariantCulture, $$"""[{"op": "create_box", "name": "ground", "min": [{{-half - 10}}, -1, {{-half - 10}}], "max": [{{half + 10}}, 0, {{half + 10}}]}{{more}}""");
    }

    // The same heap, but it is only there while the level plays.
    private static string MadeHeap(int count)
    {
        var across = Across(count);
        var half = across * 0.35f;
        return string.Create(CultureInfo.InvariantCulture, $$$"""
            {"fluint_script":1,"beat":1}
            {"name":"start","box":"start","then":"all"}
            {"name":"all","box":"repeat","set":{"times":{{{count}}}},"then":{"each":"make"}}
            {"name":"column","box":"remainder","from":{"a":"all"},"set":{"b":{{{across}}}}}
            {"name":"rows","box":"divided-by","from":{"a":"all"},"set":{"b":{{{across}}}}}
            {"name":"whole rows","box":"round-down","from":{"a":"rows"}}
            {"name":"row","box":"remainder","from":{"a":"whole rows"},"set":{"b":{{{across}}}}}
            {"name":"layers","box":"divided-by","from":{"a":"all"},"set":{"b":{{{across * across}}}}}
            {"name":"layer","box":"round-down","from":{"a":"layers"}}
            {"name":"right","box":"times","from":{"a":"column"},"set":{"b":0.7}}
            {"name":"ahead","box":"times","from":{"a":"row"},"set":{"b":0.7}}
            {"name":"up","box":"times","from":{"a":"layer"},"set":{"b":0.7}}
            {"name":"third","box":"remainder","from":{"a":"layer"},"set":{"b":3}}
            {"name":"aside","box":"times","from":{"a":"third"},"set":{"b":0.11}}
            {"name":"corner","box":"go","from":{"right":"aside","ahead":"aside"},"set":{"from":[{{{-half}}},0.5,{{{half}}}]}}
            {"name":"at","box":"go","from":{"from":"corner","right":"right","ahead":"ahead","up":"up"}}
            {"name":"make","box":"make-block","from":{"at":"at"},"set":{"long":0.4,"thick":0.45},"then":"loose"}
            {"name":"loose","box":"set-loose","from":{"block":"make.block"}}
            """);
    }
}
