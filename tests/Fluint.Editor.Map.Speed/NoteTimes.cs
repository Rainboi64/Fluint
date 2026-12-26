//
// NoteTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Threading;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times what the notes about problems cost: in every frame, after a change, and beside the picture.</summary>
internal static class NoteTimes
{
    public static void Run(int pieces, string samples)
    {
        foreach (var (sample, break_) in new (string?, string?)[]
                 {
                     (null, null), ("engine.json", null), ("engine.json", """{"op": "set_joint", "joint": "pinion-gear", "teeth": 21}"""),
                     ("cart-with-a-motor.json", """{"op": "set_loose", "objects": ["bed"], "loose": false}""")
                 })
        {
            using var lab = new Lab("Metal");
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            Scenes.Blocks(lab.Document, pieces);
            lab.Workspace.Documents.Add(lab.Document);
            lab.Workspace.Current = lab.Document;
            if (sample != null)
            {
                lab.Do(File.ReadAllText(Path.Combine(samples, sample)));
            }

            if (break_ != null)
            {
                lab.Do(break_);
            }

            Console.WriteLine($"{pieces:#,0} blocks{(sample == null ? "" : $" and {sample}")}{(break_ == null ? "" : ", with something wrong")}");
            var checker = lab.Get<ILevelChecker>();
            var notes = new ProblemNotes(checker, lab.Get<IBackground>());
            var map = new MapController(lab.Workspace, lab.Get<ILevelEditor>(), lab.Get<ILevelDocuments>(), lab.Get<ISolidTriangulator>(), () => []);
            for (var i = 0; i < 1000; i++)
            {
                notes.Update(map);
            }

            var bytes = GC.GetAllocatedBytesForCurrentThread();
            Time("a frame, for the notes", 10_000, () => notes.Update(map));
            Console.WriteLine($"  bytes in such a frame                    {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 10_000.0,10:0.0}");
            Time("which rules look, after a change", 100, () => checker.RulesForNotes(lab.Document));
            var rules = checker.RulesForNotes(lab.Document);
            if (rules.Count == 0)
            {
                continue;
            }

            var copy = lab.Document.CopyToRead();
            var (slices, worst) = (0, 0.0);
            var copying = lab.Document.BeginCopyToRead();
            for (var isDone = false; !isDone; slices++)
            {
                var clock = Stopwatch.StartNew();
                isDone = copying.Continue(TimeSpan.FromMilliseconds(0.5));
                worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
            }

            Console.WriteLine($"  reading the level: {slices} frames, at most   {worst,10:0.0000} ms");
            Time("beside the picture: the copy", 1, () => copying.Finish());
            Time("beside the picture: looking", 5, () => checker.Check(lab.Document.CopyToRead(), rules));
            foreach (var finding in checker.Check(copy, rules).Findings)
            {
                Time($"beside the picture: repairs, {finding.Code}", 3, () => checker.RepairsFor(copy, finding));
            }
        }

        static void Time(string what, int times, Action act)
        {
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < times; i++)
            {
                act();
            }

            Console.WriteLine($"  {what,-40} {clock.Elapsed.TotalMilliseconds / times,10:0.0000} ms");
        }
    }
}
