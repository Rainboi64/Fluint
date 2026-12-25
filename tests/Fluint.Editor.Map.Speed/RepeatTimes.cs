//
// RepeatTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times a repeat with many copies: a picture of it, and one after its numbers or its first have changed.</summary>
internal static class RepeatTimes
{
    public static void Run(string backend, int count, int frames)
    {
        foreach (var isRepeat in new[] { false, true })
        {
            using var lab = new Lab(backend);
            var side = (int)Math.Ceiling(Math.Sqrt(count));
            lab.Do("""{"op": "create_arch", "name": "first", "min": [0, 0, 0], "max": [2, 2, 0.4], "thickness": 0.4, "material": "stone"}""");
            if (isRepeat)
            {
                lab.Do($$"""{"op": "repeat", "objects": ["first"], "kind": "grid", "count": {{side}}, "count_z": {{side}}, "step": [3, 0, 2], "name": "all"}""");
            }
            else
            {
                lab.Do($$"""[{"op": "repeat", "objects": ["first"], "kind": "grid", "count": {{side}}, "count_z": {{side}}, "step": [3, 0, 2], "name": "all"}, {"op": "make_plain", "objects": ["all"]}]""");
            }

            var camera = new LevelCamera(new Vector3(side * 1.5f, side, side * 3), new Vector3(side * 1.5f, 0, side), 60) { View = LevelView.Perspective };
            var view = new MapView(LevelView.Perspective, camera, new Vector2(1600, 900));
            do
            {
                lab.Draw(view, 1);
                Thread.Sleep(1);
            } while (lab.Scene.IsWaiting);

            Console.WriteLine(isRepeat ? $"One repeat of {side * side:#,0} arches" : $"{side * side:#,0} arches, each an object of its own");
            Time("a picture", _ => { });
            Time("with all of it selected", _ => { }, isRepeat ? [lab.Id("all")] : [.. lab.Document.Objects().Select(lab.Document.IdOf)]);
            if (isRepeat)
            {
                Time("the distance changes", i => lab.Do(LevelJson.Serialize(new { op = "set_repeat", @object = "all", step = new Vector3(3 + i % 10 * 0.01f, 0, 2) })));
                Time("the number changes", i => lab.Do(LevelJson.Serialize(new { op = "set_repeat", @object = "all", count = side - i % 2 })));
                Time("the first moves", i => lab.Do(LevelJson.Serialize(new { op = "translate", objects = new[] { "first" }, by = new Vector3(0, i % 2 == 0 ? 0.25f : -0.25f, 0) })));
            }
            else
            {
                Time("one of them moves", i => lab.Do(LevelJson.Serialize(new { op = "translate", objects = new[] { "first" }, by = new Vector3(0, i % 2 == 0 ? 0.25f : -0.25f, 0) })));
            }

            void Time(string name, Action<int> before, IReadOnlyCollection<StableId>? selected = null)
            {
                var times = new List<double>();
                for (var i = 0; i < frames * 2; i++)
                {
                    var clock = Stopwatch.StartNew();
                    before(i);
                    lab.Draw(view, 1, selected);
                    lab.Finish();
                    if (i >= frames)
                    {
                        times.Add(clock.Elapsed.TotalMilliseconds);
                    }
                }

                times.Sort();
                Console.WriteLine($"  {name,-26} {times[times.Count / 2],8:0.00} ms, the slowest {times[^1],8:0.00} ms");
            }
        }
    }
}
