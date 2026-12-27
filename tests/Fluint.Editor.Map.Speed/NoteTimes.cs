//
// NoteTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;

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

        Time("a copy to read", 3, () => lab.Document.CopyToRead());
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
