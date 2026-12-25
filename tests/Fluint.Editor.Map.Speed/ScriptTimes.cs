//
// ScriptTimes.cs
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
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times a level in which scripts play: many objects that each have one, and many copies of a prefab with one in it.</summary>
internal static class ScriptTimes
{
    private const float Scale = 2;
    private static readonly Vector2 Size = new(1600, 900);

    // Goes round in a circle, a little further in every step.
    private const string Round = """
        {"fluint_script":1,"beat":0.008}
        {"variable":"From","type":"place"}
        {"name":"start","box":"start","then":"remember"}
        {"name":"remember","box":"set:From","from":{"to":"itself"}}
        {"name":"itself","box":"own-block"}
        {"name":"from","box":"get:From"}
        {"name":"beat","box":"beat","then":"move"}
        {"name":"time","box":"time"}
        {"name":"angle","box":"times","from":{"a":"time"},"set":{"b":90}}
        {"name":"sine","box":"sine","from":{"a":"angle"}}
        {"name":"cosine","box":"cosine","from":{"a":"angle"}}
        {"name":"there","box":"go","from":{"from":"from","ahead":"sine","right":"cosine"}}
        {"name":"move","box":"move-block","from":{"block":"itself","to":"there"}}
        """;

    public static void Run(string backend, int objects, int copies, string samples)
    {
        Console.WriteLine($"{backend}"
#if DEBUG
                          + ", debug build"
#endif
        );
        Measure($"{objects} objects, each with a script on every step", lab =>
        {
            lab.Get<IVirtualFileSystem>().Write("scripts/round.script", Encoding.UTF8.GetBytes(Round));
            var text = new StringBuilder("[");
            for (var i = 0; i < objects; i++)
            {
                var (x, z) = (i % 40 * 3, i / 40 * 3);
                text.Append(CultureInfo.InvariantCulture, $$"""{"op":"create_box","name":"b{{i}}","min":[{{x}},0,{{z}}],"max":[{{x + 1}},1,{{z + 1}}]},{"op":"add_script","objects":["b{{i}}"],"script":"round"},""");
            }

            lab.Do(text.Append("""{"op":"create_box","name":"ground","min":[-5,-1,-5],"max":[125,0,125]}]""").ToString());
        });
        Measure($"{copies} copies of a door, and people who walk through", lab =>
        {
            foreach (var name in new[] { "door", "walk" })
            {
                lab.Get<IVirtualFileSystem>().Write($"scripts/{name}.script", File.ReadAllBytes(Path.Combine(samples, $"{name}.script")));
            }

            lab.Do(File.ReadAllText(Path.Combine(samples, "doors.json")));
            var text = new StringBuilder("[");
            for (var i = 0; i < copies - 3; i++)
            {
                var (x, z) = (i % 20 * 2, 20 + i / 20 * 10);
                text.Append(CultureInfo.InvariantCulture, $$"""{"op":"place_copy","prefab":"door","name":"d{{i}}","position":[{{x}},0,{{z}}]},""");
                if (i % 10 == 0)
                {
                    text.Append(CultureInfo.InvariantCulture, $$"""{"op":"create_box","name":"p{{i}}","min":[{{x - 0.2}},0,{{z + 3}}],"max":[{{x + 0.2}},1.7,{{z + 3.4}}]},{"op":"set_entity","objects":["p{{i}}"],"class":"person"},{"op":"add_script","objects":["p{{i}}"],"script":"walk","settings":{"Far":7} },""");
                }
            }

            lab.Do(text.Append("""{"op":"create_box","name":"wide","min":[-5,-1,10],"max":[45,0,80]}]""").ToString());
        });
        return;

        void Measure(string name, Action<Lab> build)
        {
            using var lab = new Lab(backend);
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            build(lab);
            var runner = lab.Get<ILevelRunner>();
            var box = lab.Document.Bounds()!.Value;
            var view = new MapView(LevelView.Perspective, new MapView(LevelView.Perspective, new LevelCamera(box.Center + new Vector3(10, 10, 14), box.Center, 50), Size).Framing(box), Size);
            lab.Draw(view, Scale);
            lab.Finish();
            var clock = Stopwatch.StartNew();
            runner.RunTo(lab.Document, LevelMotion.TimeStep);
            var play = clock.Elapsed.TotalMilliseconds;
            runner.RunTo(lab.Document, 2);
            var (steps, pictures) = (new List<double>(), new List<double>());
            for (var i = 1; i <= 240; i++)
            {
                var start = Stopwatch.GetTimestamp();
                runner.RunTo(lab.Document, 2 + i * LevelMotion.TimeStep);
                steps.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                start = Stopwatch.GetTimestamp();
                lab.Draw(view, Scale);
                pictures.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                lab.Finish();
            }

            Console.WriteLine($"  {name}: Play {play:0} ms, step {At(steps, 50):0.000} ms (95%: {At(steps, 95):0.000}), picture {At(pictures, 50):0.00} ms (95%: {At(pictures, 95):0.00})");
        }
    }

    private static double At(List<double> times, int percent)
    {
        return times.Order().ElementAt(times.Count * percent / 100);
    }
}
