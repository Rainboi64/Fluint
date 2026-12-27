//
// KeptTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Storage;
using Fluint.Storage;

namespace Fluint.Editor.Map.Speed;

/// <summary>What it costs a frame that unsaved work is kept: somebody changes a large level again and again, once without that and once with it.</summary>
internal static class KeptTimes
{
    public static void Run(string backend, int pieces, int seconds, bool rehearsed)
    {
        var folder = Directory.CreateTempSubdirectory("fluint-kept-speed-").FullName;
        using var files = new KeptFiles(folder);
        using var lab = new Lab(backend, null, services => services.AddInstance<IKeptFiles>(files));
        Scenes.Blocks(lab.Document, pieces);
        lab.Document.Path = "levels/large.level";
        lab.Document.SavedRevision = lab.Document.Revision;
        lab.Workspace.Documents.Add(lab.Document);
        lab.Workspace.Current = lab.Document;
        var kept = lab.Get<IKeptWork>();
        var view = new MapView(LevelView.Perspective, new LevelCamera(new Vector3(60, 70, 90), Vector3.Zero, 60), new Vector2(1600, 900));
        var some = lab.Document.IdOf(lab.Document.Objects()[0]);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        Console.WriteLine($"{backend}, {pieces:#,0} blocks"
#if DEBUG
                          + ", debug build"
#endif
        );
        Watch("warming up", false);
        if (rehearsed)
        {
            // What runs for the first time is compiled first, which is a few milliseconds of their own.
            var small = lab.Get<ILevelDocuments>().Create();
            Scenes.Blocks(small, 10);
            lab.Workspace.Documents.Add(small);
            for (var clock = Stopwatch.StartNew(); kept.KeptAt(small) == null && clock.Elapsed.TotalSeconds < 20; Thread.Sleep(5))
            {
                kept.Update();
            }

            lab.Workspace.Documents.Remove(small);
            kept.Update();
        }

        Watch("without", false);
        Watch("kept, the first copy", true);
        Watch("kept, later ones", true);
        Watch("without, again", false);
        var idle = Stopwatch.StartNew();
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        lab.Document.SavedRevision = lab.Document.Revision;
        kept.Update();
        for (var i = 0; i < 100_000; i++)
        {
            kept.Update();
        }

        Console.WriteLine($"  nothing to keep: {idle.Elapsed.TotalMilliseconds / 100:0.000} µs in a frame, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 100_000.0:0.0} bytes");
        Directory.Delete(folder, true);

        void Watch(string what, bool isKept)
        {
            var (frames, own, pauses, copies, before) = (new List<double>(), new List<double>(), 0.0, 0, kept.KeptAt(lab.Document));
            var all = Stopwatch.StartNew();
            for (var next = TimeSpan.Zero; all.Elapsed.TotalSeconds < seconds;)
            {
                if (all.Elapsed >= next && all.Elapsed.TotalSeconds < seconds - 3)
                {
                    next = all.Elapsed + TimeSpan.FromSeconds(2.5); // Longer than it waits, so that each change is kept.
                    lab.Do($$"""{"op":"translate","objects":["{{some}}"],"by":[0.1,0,0]}""");
                }

                var pause = GC.GetTotalPauseDuration();
                var frame = Stopwatch.StartNew();
                if (isKept)
                {
                    kept.Update();
                    // The collector stops every thread, whoever has made the garbage. It is said by itself.
                    var (took, paused) = (frame.Elapsed.TotalMilliseconds, (GC.GetTotalPauseDuration() - pause).TotalMilliseconds);
                    own.Add(took - paused);
                    if (took > 1)
                    {
                        Console.WriteLine($"    frame {frames.Count}: {took:0.00} ms, {paused:0.00} of that the collector");
                    }
                }

                lab.Draw(view, 1);
                lab.Finish();
                frames.Add(frame.Elapsed.TotalMilliseconds);
                pauses = Math.Max(pauses, (GC.GetTotalPauseDuration() - pause).TotalMilliseconds);
                if (kept.KeptAt(lab.Document) is var at && at != before)
                {
                    (before, copies) = (at, copies + 1);
                }

                Thread.Sleep(Math.Max(0, 8 - (int)frame.ElapsedMilliseconds));
            }

            frames.Sort();
            own.Sort();
            Console.WriteLine($"  {what,-22} frame {frames[frames.Count / 2]:0.00} ms, one in a hundred {frames[frames.Count * 99 / 100]:0.00}, slowest {frames[^1]:0.00}; longest pause of the collector {pauses:0.0}"
                              + (isKept ? $"; of that for keeping {own[own.Count / 2]:0.0000}, slowest {own[^1]:0.00}; {copies} copies" : ""));
        }
    }
}
