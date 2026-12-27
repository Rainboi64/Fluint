//
// Measure.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times frames of one level.</summary>
internal static class Measure
{
    // 3200 x 1800 pixels, as a panel of 1600 x 900 points on a sharp screen.
    private const float Scale = 2;
    private static readonly Vector2 Size = new(1600, 900);

    public static void Run(string backend, string scene, int pieces, int each, int forms, int frames, string? save, string? look)
    {
        using var lab = new Lab(backend) { Look = look };
        var (managed, card) = Memory(lab);
        switch (scene)
        {
            case "forest": Scenes.Forest(lab.Document, pieces, each, forms); break;
            case "copies": Scenes.Copies(lab.Document, pieces / 7, forms); break;
            case "blocks": Scenes.Blocks(lab.Document, pieces); break;
            default: throw new ArgumentException($"Unknown scene '{scene}'. Use forest, copies or blocks.");
        }

        var (managedLevel, _) = Memory(lab);
        Console.WriteLine($"{backend}, {scene}, {pieces:#,0} pieces, {(scene == "blocks" ? "" : $"{forms} forms, ")}{(look == null ? "" : $"look {look}, ")}{Size.X * Scale}x{Size.Y * Scale}"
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
            LookPictures.Save(lab, lab.Draw(Overview(0), Scale), save + "-overview.png");
            LookPictures.Save(lab, lab.Draw(Inside(0), Scale), save + "-inside.png");
            LookPictures.Save(lab, lab.Draw(Flat(LevelView.Top, 0), Scale), save + "-top.png");
            LookPictures.Save(lab, lab.Draw(Flat(LevelView.Front, 0), Scale), save + "-front.png");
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

    /// <summary>One table with all looks: how long a picture takes that has to be drawn again.</summary>
    /// <param name="isCut">With all views cut through the middle, and one more column: the camera stands still and the plane moves.</param>
    public static void Looks(string backend, string? project, string? level, int pieces, int frames, string? only, bool isCut = false, string? from = null, string air = "", bool isMoving = false, bool isShort = false)
    {
        using var lab = new Lab(backend, project);
        var camera = from == null ? default(LevelCamera?) : LookPictures.CameraFrom(from);
        LookPictures.Open(lab, null, pieces); // So that the program has started, and what is measured is the level.
        var bounds = lab.Document.Bounds()!.Value;
        UntilWhole();
        lab.Show(lab.Get<ILevelDocuments>().Create());
        var clock = Stopwatch.StartNew();
        isMoving &= level is not (null or "forest"); // An edit there would look for the files of its prefabs.
        lab.Air = air;
        LookPictures.Open(lab, level ?? "forest", pieces);
        var opened = clock.Elapsed.TotalMilliseconds;
        bounds = lab.Document.Bounds()!.Value;
        UntilWhole();
        Console.WriteLine($"{backend}, {(level is null or "forest" ? $"forest of {pieces:#,0} pieces" : Path.GetFileName(level))}, {Size.X * Scale}x{Size.Y * Scale}, processor / graphics card in ms, where it does not say that: processor and both together");
        Console.WriteLine($"  opened after {opened:0} ms, whole picture after {clock.Elapsed.TotalMilliseconds:0} ms");
        Console.WriteLine(isShort ? $"  {"",-12}{"3D",18}{(isMoving ? "moving a block" : ""),18}" : $"  {"",-12}{"3D",18}{"top",18}{"front",18}{"four views",18}{"standing still",18}{(isCut ? "moving the plane" : isMoving ? "moving a block" : ""),18}");
        foreach (var look in lab.Looks.Select(entry => entry.Name).Where(name => only == null || only.Split(',').Contains(name)))
        {
            lab.Look = look;
            if (isMoving && lab.Document.FindByName("moved").Count == 0)
            {
                lab.Do("""{"op": "create_box", "name": "moved", "min": [0,1,0], "max": [0.5,1.5,0.5], "material": "paint"}""");
            }

            for (var i = 0; i < 40; i++)
            {
                (isShort ? _ => lab.Draw(View(LevelView.Perspective, 0, Size), Scale) : (Action<int>)All)(0); // Shaders, images and shapes.
                Thread.Sleep(3);
            }

            if (isShort)
            {
                Refined(); // Until the light on the faces is whole.
                Console.WriteLine($"  {look,-12}{Time(i => lab.Draw(View(LevelView.Perspective, i, Size), Scale)),18}{(isMoving ? Time(MoveBlock) : ""),18}");
                continue;
            }

            Console.WriteLine($"  {look,-12}{Time(i => lab.Draw(View(LevelView.Perspective, i, Size), Scale)),18}{Time(i => lab.Draw(View(LevelView.Top, i, Size), Scale)),18}"
                              + $"{Time(i => lab.Draw(View(LevelView.Front, i, Size), Scale)),18}{Time(All),18}{Time(_ => lab.Draw(Refined(), Scale)),18}"
                              + (isCut ? $"{Time(i => lab.Draw(View(LevelView.Perspective, 0, Size, i * 0.01f), Scale)),18}" : isMoving ? $"{Time(MoveBlock),18}" : ""));
        }

        return;

        // A view that stands still is drawn a few times more until it is as good as it can be. What counts is that it is over then.
        MapView Refined()
        {
            var view = View(LevelView.Perspective, 0, Size);
            do
            {
                lab.Draw(view, Scale);
            } while (lab.Renderer.IsRefining(view.Id));

            return view;
        }

        void MoveBlock(int step)
        {
            lab.Do($$"""{"op": "translate", "objects": ["moved"], "by": [{{(step % 2 == 0 ? 0.25 : -0.25)}},0,0]}""");
            lab.Draw(View(LevelView.Perspective, 0, Size), Scale);
        }

        // Every shape and every image is there.
        void UntilWhole()
        {
            for (var ready = 0; ready < 2;)
            {
                var images = lab.Renderer.Textures.Version;
                lab.Draw(View(LevelView.Perspective, 0, Size), Scale);
                ready = images == lab.Renderer.Textures.Version && !lab.Scene.IsWaiting ? ready + 1 : 0;
            }

            lab.Finish();
        }

        // As in a window: each has a quarter of the space.
        void All(int step)
        {
            foreach (var kind in Enum.GetValues<LevelView>())
            {
                lab.Draw(View(kind, step, Size / 2), Scale);
            }
        }

        MapView View(LevelView kind, int step, Vector2 size, float moved = 0)
        {
            if (kind == LevelView.Perspective && camera is { } place)
            {
                return new MapView(kind, new MapView(kind, place, size).Panned(new Vector2(step, 0)), size);
            }

            var (sin, cos) = MathF.SinCos(step * 0.02f + 0.6f);
            var first = kind == LevelView.Perspective
                ? new LevelCamera(bounds.Center + new Vector3(sin, 0.5f, cos) * bounds.Size.Length(), bounds.Center, 60)
                : new LevelCamera(bounds.Center, bounds.Center, 1);
            var view = new MapView(kind, new MapView(kind, first, size).Framing(bounds), size);
            view = kind == LevelView.Perspective ? new MapView(kind, view.ZoomedAt(size / 2, 0.62f), size) : view;
            return new MapView(kind, view.Panned(new Vector2(step, 0)), size, section: isCut ? ViewSection.Through(bounds.Center + new Vector3(0, 0, moved), Vector3.UnitZ) : null);
        }

        string Time(Action<int> frame)
        {
            var (cpu, gpu, all) = (new List<double>(), new List<double>(), new List<double>());
            for (var i = 0; i < frames; i++)
            {
                lab.Finish();
                var (before, start) = (lab.GpuMilliseconds, Stopwatch.GetTimestamp());
                frame(i + 1);
                cpu.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                lab.Finish();
                all.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                gpu.Add(lab.GpuMilliseconds - before);
            }

            return Middle(gpu) is > 0 and var card ? $"{Middle(cpu):0.0} / {card:0.0}" : $"{Middle(cpu):0.0} ({Middle(all):0.0})";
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
