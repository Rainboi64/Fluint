//
// NoteTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times what the notes about problems cost: all rules on a whole level, a change of one object, and every frame.</summary>
internal static class NoteTimes
{
    public static void Run(string backend, int pieces, string? project, string? level)
    {
        using var lab = new Lab(backend, project);
        if (level == null)
        {
            Scenes.Blocks(lab.Document, pieces);
        }
        else
        {
            LookPictures.Open(lab, level, pieces);
        }

        var checker = lab.Get<ILevelChecker>();
        Console.WriteLine($"{level ?? "blocks"}: {lab.Document.Objects().Count:#,0} objects");
        foreach (var rule in checker.GetRules())
        {
            if (rule.Name is "geometry" or "overlap" or "duplicate" || pieces <= 5000)
            {
                var found = 0;
                Time($"all of the level: {rule.Name}", 1, () => found = checker.Check(lab.Document, [rule.Name]).Findings.Count);
                Console.WriteLine($"    {found:#,0} found");
            }
        }

        lab.Workspace.Documents.Add(lab.Document);
        lab.Workspace.Current = lab.Document;
        var map = new MapController(lab.Workspace, lab.Get<ILevelEditor>(), lab.Get<ILevelDocuments>(), lab.Get<ISolidTriangulator>(), () => [new SelectTool()], prefabs: lab.Get<IPrefabs>());
        map.State.Panes["2"] = new MapPane(default, new Vector2(1600, 900));
        var background = new Watched();
        var notes = new ProblemNotes(checker, background);
        WatchUntilQuiet("the level is opened, for the first time in the program");
        map.State.ShowsProblems = false;
        notes.Update(map);
        map.State.ShowsProblems = true;
        notes.Update(map);
        WatchUntilQuiet("the level is opened");
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        Time("a frame, nothing changes", 100_000, () => notes.Update(map));
        Console.WriteLine($"    {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 100_000.0:0.0} bytes in such a frame");
        var some = lab.Document.IdOf(lab.Document.Objects().First(entity => lab.Document.KindOf(entity) is LevelObjectKind.Solid or LevelObjectKind.Copy));
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        foreach (var by in (double[])[0.3, 0.3, 0.3, -0.9, 0.9, -0.9, 0.9])
        {
            lab.Do(FormattableString.Invariant($$"""{"op": "translate", "objects": ["{{some}}"], "by": [{{by}}, 0, 0]}"""));
            WatchUntilQuiet("one object is moved");
        }

        // As the window does it: a little in every picture, the rest on another thread.
        void WatchUntilQuiet(string what)
        {
            background.Clear();
            Thread.Sleep(310);
            var (frames, worst, quiet, over, pauses, at) = (0, 0.0, 0, 0, 0.0, 0);
            while (quiet < 20)
            {
                var pause = GC.GetTotalPauseDuration();
                var clock = Stopwatch.StartNew();
                notes.Update(map);
                var took = clock.Elapsed.TotalMilliseconds;
                // The collector stops every thread, whoever has made the garbage. It is said by itself.
                var paused = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
                at = took - paused > worst ? frames : at;
                (worst, pauses) = (Math.Max(worst, took - paused), Math.Max(pauses, paused));
                over += took - paused > 1 ? 1 : 0;
                frames++;
                quiet = background.IsBusy || background.Pieces == 0 && frames < 2000 ? 0 : quiet + 1;
                Thread.Sleep(1);
            }

            Console.WriteLine($"  {what}: on the thread of the picture at most {worst:0.000} ms (frame {at}), {over} of {frames} frames over 1 ms, longest pause of the collector {pauses:0.0} ms; beside it {background.All:0.0} ms in {background.Pieces} pieces, the longest {background.Longest:0.0} ms");
        }
    }

    /// <summary>Other threads, with a clock.</summary>
    private sealed class Watched : IBackground
    {
        private volatile Task _last = Task.CompletedTask;

        public double All { get; private set; }

        public double Longest { get; private set; }

        public int Pieces { get; private set; }

        public bool IsBusy => !_last.IsCompleted;

        public void Clear()
        {
            (All, Longest, Pieces) = (0, 0, 0);
        }

        public IBackgroundWork Start(string name, Func<bool> step, BackgroundKind kind = BackgroundKind.Usual)
        {
            var task = Task.Run(() =>
            {
                for (var isMore = true; isMore;)
                {
                    var clock = Stopwatch.StartNew();
                    isMore = step();
                    var took = clock.Elapsed.TotalMilliseconds;
                    (All, Longest, Pieces) = (All + took, Math.Max(Longest, took), Pieces + 1);
                }
            });
            _last = task;
            return new Work(task);
        }

        private sealed class Work(Task task) : IBackgroundWork
        {
            public bool HasEnded => task.IsCompleted;

            public bool Wait(TimeSpan patience)
            {
                return task.Wait(patience);
            }
        }
    }

    private static void Time(string what, int times, Action act)
    {
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < times; i++)
        {
            act();
        }

        Console.WriteLine($"  {what,-52} {clock.Elapsed.TotalMilliseconds / times,12:0.0000} ms");
    }
}
