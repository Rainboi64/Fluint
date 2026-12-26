//
// GroundTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times ground: at rest, while a small place of it is shaped by hand, and while all of it is.</summary>
internal static class GroundTimes
{
    private const float Scale = 2;
    private static readonly Vector2 Size = new(1600, 900);

    /// <param name="backend">Metal, GL33 or VK.</param>
    /// <param name="side">So many metres and cells from west to east, and as many from north to south.</param>
    public static void Run(string backend, int side)
    {
        Console.WriteLine($"{backend}, ground of {side} x {side} cells"
#if DEBUG
                          + ", debug build"
#endif
        );
        using var lab = new Lab(backend);
        lab.Do($$"""{"op":"create_ground","name":"land","size":[{{side}},{{side}}],"material":"grass"}""");
        lab.Do("""{"op":"shape_ground","ground":"land","how":"raise","points":[[0,0,0]],"size":100,"strength":20}""");
        var box = lab.Document.Bounds()!.Value;
        var first = new LevelCamera(box.Center + new Vector3(-0.25f, 0.5f, 1) * box.Size.Length(), box.Center, 40);
        var view = new MapView(LevelView.Perspective, new MapView(LevelView.Perspective, first, Size).Framing(box), Size);
        var aside = new MapView(LevelView.Perspective, view.ZoomedAt(Size / 2, 1.001f), Size);
        var clock = Stopwatch.StartNew();
        lab.Draw(view, Scale);
        lab.Finish();
        Console.WriteLine($"  the first picture        {clock.Elapsed.TotalMilliseconds,8:0.0} ms");
        Time("at rest", null);
        Time("a small place is shaped", 8);
        Time("all of it is shaped", MathF.Min(side * 1.5f, 1000));

        void Time(string name, float? hand)
        {
            var (steps, pictures, all) = (new List<double>(), new List<double>(), new List<double>());
            for (var i = 1; i <= 80; i++)
            {
                clock.Restart();
                if (hand is { } size)
                {
                    lab.Do(LevelJson.Serialize(new { op = "shape_ground", ground = "land", how = "raise", points = new[] { Vector3.Zero }, size, strength = 0.1f }));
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

            Console.WriteLine($"  {name,-24} shaping {Middle(steps),7:0.00} ms, picture {Middle(pictures),7:0.00} ms, with the card {Middle(all),7:0.00} ms");
        }
    }

    private static double Middle(List<double> times)
    {
        return times.Order().ElementAt(times.Count / 2);
    }
}
