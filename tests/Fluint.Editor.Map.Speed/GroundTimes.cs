//
// GroundTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times a surface that is made from a grid of values: at rest, while a small place of it changes, and while every cell does.</summary>
internal static class GroundTimes
{
    private const float Scale = 2;
    private static readonly Vector2 Size = new(1600, 900);

    /// <param name="backend">Metal, GL33 or VK.</param>
    /// <param name="side">So many cells from west to east, and as many from north to south.</param>
    public static void Run(string backend, int side)
    {
        Console.WriteLine($"{backend}, a surface of {side} x {side} cells"
#if DEBUG
                          + ", debug build"
#endif
        );
        var folder = Directory.CreateTempSubdirectory("fluint-ground-");
        try
        {
            var scripts = folder.CreateSubdirectory("scripts").FullName;
            var head = $$"""
                {"fluint_script":1,"beat":0.01,"grid":{"name":"ground","size":[{{side}},1,{{side}}],"cell":1} }
                {"variable":"Height","type":"number","per":"cell","of":"level"}

                """;
            File.WriteAllText(Path.Combine(scripts, "small.script"), head + $$"""
                {"name":"beat","box":"beat","then":"up"}
                {"name":"up","box":"increase:Height","from":{"cell":"middle"},"set":{"by":0.01} }
                {"name":"middle","box":"cell-at","set":{"at":[{{side / 2}}.5,0.5,{{side / 2}}.5]} }
                """);
            File.WriteAllText(Path.Combine(scripts, "all.script"), head + """
                {"name":"beat","box":"every-cell","then":"up"}
                {"name":"up","box":"increase:Height","from":{"by":"bit"}}
                {"name":"bit","box":"random","set":{"from":-0.1,"to":0.1}}
                """);
            foreach (var script in new[] { null, "small", "all" })
            {
                Time(backend, folder.FullName, side, script);
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static void Time(string backend, string project, int side, string? script)
    {
        using var lab = new Lab(backend, project);
        lab.Do($$"""
            [{"op":"set_grid","grid":"ground","size":[{{side}},1,{{side}}],"cell":1},
             {"op":"set_value","value":"Height","type":"number","grid":"ground","default":4},
             {"op":"create_surface","name":"land","value":"Height","material":"grass"},
             {"op":"create_box","name":"sky","min":[0,40,0],"max":[1,41,1]}]
            """);
        if (script != null)
        {
            lab.Do($$"""{"op":"add_script","script":"{{script}}","objects":["sky"]}""");
        }

        var box = lab.Document.Bounds()!.Value;
        var first = new LevelCamera(box.Center + new Vector3(-0.25f, 0.5f, 1) * box.Size.Length(), box.Center, 40);
        var view = new MapView(LevelView.Perspective, new MapView(LevelView.Perspective, first, Size).Framing(box), Size);
        var aside = new MapView(LevelView.Perspective, view.ZoomedAt(Size / 2, 1.001f), Size);
        var clock = Stopwatch.StartNew();
        lab.Draw(view, Scale);
        lab.Finish();
        if (script == null)
        {
            Console.WriteLine($"  the first picture        {clock.Elapsed.TotalMilliseconds,8:0.0} ms");
        }

        var runner = lab.Get<ILevelRunner>();
        var (steps, pictures, all) = (new List<double>(), new List<double>(), new List<double>());
        for (var i = 1; i <= 80; i++)
        {
            clock.Restart();
            if (script != null)
            {
                runner.RunTo(lab.Document, i * 0.01 + 0.005);
            }

            var step = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            // Another view each time, as otherwise the last picture would do.
            lab.Draw(i % 2 == 0 ? view : aside, Scale);
            var picture = clock.Elapsed.TotalMilliseconds;
            lab.Finish();
            if (i <= 20)
            {
                continue; // .NET still improves the code.
            }

            steps.Add(step);
            pictures.Add(picture);
            all.Add(clock.Elapsed.TotalMilliseconds);
        }

        var name = script switch { null => "at rest", "small" => "one cell changes", _ => "every cell changes" };
        Console.WriteLine($"  {name,-24} beat {Middle(steps),7:0.00} ms, picture {Middle(pictures),7:0.00} ms, with the card {Middle(all),7:0.00} ms");
    }

    private static double Middle(List<double> times)
    {
        return times.Order().ElementAt(times.Count / 2);
    }
}
