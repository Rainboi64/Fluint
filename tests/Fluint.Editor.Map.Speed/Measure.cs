//
// Measure.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times frames of one level.</summary>
internal static class Measure
{
    // 3200 x 1800 pixels, as a panel of 1600 x 900 points on a sharp screen.
    private const float Scale = 2;
    private static readonly Vector2 Size = new(1600, 900);

    public static void Run(string backend, string scene, int pieces, int each, int forms, int frames, string? save)
    {
        using var lab = new Lab(backend);
        var (managed, card) = Memory(lab);
        switch (scene)
        {
            case "forest": Scenes.Forest(lab.Document, pieces, each, forms); break;
            case "copies": Scenes.Copies(lab.Document, pieces / 7, forms); break;
            case "blocks": Scenes.Blocks(lab.Document, pieces); break;
            default: throw new ArgumentException($"Unknown scene '{scene}'. Use forest, copies or blocks.");
        }

        var (managedLevel, _) = Memory(lab);
        Console.WriteLine($"{backend}, {scene}, {pieces:#,0} pieces, {(scene == "blocks" ? "" : $"{forms} forms, ")}{Size.X * Scale}x{Size.Y * Scale}"
#if DEBUG
                          + ", debug build"
#endif
        );

        var ground = MathF.Sqrt(lab.Document.Registry.EntityCount) * (scene == "blocks" ? 2 : 7);
        var clock = Stopwatch.StartNew();
        lab.Draw(Overview(0), Scale);
        // Large shapes can be prepared in the background.
        while (lab.Scene.Update(lab.Document) || lab.Scene.IsWaiting)
        {
            Thread.Sleep(1);
        }

        lab.Draw(Overview(0), Scale);
        lab.Finish();
        Console.WriteLine($"  until the first whole picture {clock.Elapsed.TotalMilliseconds,9:0.0} ms");
        if (save != null)
        {
            Pictures.Save(lab, lab.Draw(Overview(0), Scale), save + "-overview.png");
            Pictures.Save(lab, lab.Draw(Inside(0), Scale), save + "-inside.png");
        }

        var (managedAll, cardAll) = Memory(lab);
        Console.WriteLine($"  memory: level {(managedLevel - managed) / 1e6:0} MB, views {(managedAll - managedLevel) / 1e6:0} MB, graphics card {(cardAll - card) / 1e6:0} MB");

        Time("standing still", _ => lab.Draw(Inside(0), Scale));
        Time("moving, all in view", i => lab.Draw(Overview(i + 1), Scale));
        Time("moving, inside", i => lab.Draw(Inside(i + 1), Scale));
        Time("moving, from above", i => lab.Draw(Flat(LevelView.Top, i), Scale));

        var registry = lab.Document.Registry;
        var thing = lab.Document.Objects()[lab.Document.Objects().Count / 2];
        var pose = lab.Document.PoseOf(thing);
        var id = lab.Document.IdOf(thing);
        Time("one selected and dragged", i =>
        {
            registry.Set(thing, pose with { Position = pose.Position + new Vector3(i % 20 * 0.1f, 0, 0) });
            lab.Draw(Inside(0), Scale, [id]);
        });
        foreach (var count in (int[])[1, 4, 6, 9])
        {
            // As in a window that is divided: each has a part of the pixels, its own direction and its own place.
            var some = Scale / MathF.Sqrt(count);
            for (var i = 0; i < 3; i++)
            {
                All(0, []);
            }

            Time($"{count} views, nothing happens", _ => All(0, []));
            Time($"{count} views, one camera moves", i => All(i + 1, []));
            Time($"{count} views, one is dragged", i =>
            {
                registry.Set(thing, pose with { Position = pose.Position + new Vector3(i % 20 * 0.1f, 0, 0) });
                All(0, [id]);
            });
            registry.Set(thing, pose);

            void All(int step, StableId[] selected)
            {
                for (var i = 0; i < count; i++)
                {
                    lab.Draw(Several(i, i == 0 ? step : 0), some, selected);
                }
            }
        }

        registry.Set(thing, pose);
        if (scene == "forest")
        {
            var growths = Enumerable.Range(0, frames).Select(i => Scenes.Form(1000 + i % 4, Math.Min(each, pieces))).ToList();
            Time("one grows differently", i =>
            {
                lab.Document.Growths.Set(id, growths[i]);
                do
                {
                    lab.Draw(Inside(0), Scale);
                } while (lab.Scene.IsWaiting);
            });
            var changed = registry.Create();
            registry.Set(changed, new GroupMember(id));
            Time("one piece changed by hand", i =>
            {
                registry.Set(changed, new ByHand(new PieceName($"branch {i % 40}/twig 0"), true));
                do
                {
                    lab.Draw(Inside(0), Scale);
                } while (lab.Scene.IsWaiting);
            });
            registry.Destroy(changed);
        }

        lab.Scene.Update(lab.Document);
        var overview = Overview(0);
        Time("what is under the mouse, 3D", i => ScenePicker.At(lab.Scene, overview, new Vector2(100 + i * 30, 500)), false);
        Time("what is under the mouse, flat", i => ScenePicker.At(lab.Scene, Flat(LevelView.Top, 0), new Vector2(100 + i * 30, 300)), false);
        Time("a box over everything", _ => ScenePicker.Inside(lab.Scene, overview, Vector2.Zero, Size, true), false);
        Time("a box that touches", _ => ScenePicker.Inside(lab.Scene, overview, Size * 0.3f, Size * 0.6f, false), false);
        Time("box around all", _ => lab.Document.Bounds(), false);

        lab.Restart(new LevelDocument());
        for (var i = 0; i < 8; i++)
        {
            lab.Draw(Overview(i), Scale);
            lab.Finish();
        }

        (managedAll, cardAll) = Memory(lab);
        Console.WriteLine($"  left after closing: {(managedAll - managed) / 1e6:0} MB, graphics card {(cardAll - card) / 1e6:0} MB");
        return;

        // Turns around the whole level, which fills the picture.
        MapView Overview(int step)
        {
            var (sin, cos) = MathF.SinCos(step * 0.02f + 0.4f);
            return new MapView(LevelView.Perspective, new LevelCamera(new Vector3(sin * ground * 0.75f, ground * 0.4f + 4, cos * ground * 0.75f), new Vector3(0, 1, 0), 60), Size);
        }

        // Goes through the middle of it, as high as a person.
        MapView Inside(int step)
        {
            var at = new Vector3(3.5f + step * 0.1f, 1.7f, 3.5f + step * 0.05f);
            return new MapView(LevelView.Perspective, new LevelCamera(at, at + new Vector3(1, 0.1f, 0.6f), 60), Size);
        }

        // Every second one is 3D, somewhere else in the level. The others are flat.
        MapView Several(int number, int step)
        {
            var directions = (LevelView[])[LevelView.Top, LevelView.Front, LevelView.Left, LevelView.Back];
            var view = number % 2 == 0 ? number % 4 == 0 ? Overview(number * 40 + step) : Inside(number * 40 + step) : Flat(directions[number / 2 % 4], number * 10 + step);
            return new MapView(view.Direction, view.Camera, Size, $"several-{number}");
        }

        MapView Flat(LevelView kind, int step)
        {
            return new MapView(kind, new LevelCamera(default, new Vector3(step * 0.1f, 0, 0), Math.Max(ground, 8) / 900), Size);
        }

        void Time(string what, Action<int> frame, bool isDrawn = true)
        {
            var (cpu, gpu, all) = (new List<double>(), new List<double>(), new List<double>());
            var limit = Stopwatch.StartNew();
            for (var i = 0; i < frames && (i < 5 || limit.Elapsed.TotalSeconds < 20); i++)
            {
                lab.Finish();
                var (before, start) = (lab.GpuMilliseconds, Stopwatch.GetTimestamp());
                frame(i);
                cpu.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (isDrawn)
                {
                    lab.Finish();
                    all.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    gpu.Add(lab.GpuMilliseconds - before);
                }
            }

            Console.WriteLine($"  {what,-30}{Middle(cpu),9:0.00} ms" + (isDrawn ? $"   graphics card {Middle(gpu),8:0.00} ms   both {Middle(all),8:0.00} ms" : ""));
        }
    }

    private static double Middle(List<double> times)
    {
        times.Sort();
        return times[times.Count / 2];
    }

    private static (long Managed, long Card) Memory(Lab lab)
    {
        lab.Finish();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return (GC.GetTotalMemory(true), lab.GpuMemory);
    }
}
