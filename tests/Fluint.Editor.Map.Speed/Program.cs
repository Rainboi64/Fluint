//
// Program.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels.Looks;

namespace Fluint.Editor.Map.Speed;

/// <summary>Measures the views of the map editor, or takes pictures of them to compare. README.md says how to use it.</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args is ["compare", var before, var after, ..])
        {
            return Pictures.Compare(before, after);
        }

        var backend = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : "Metal";
        if (Text("--pictures") is { } folder)
        {
            using var lab = new Lab(backend);
            Pictures.Take(lab, folder);
            return 0;
        }

        if (Text("--looks") is { } looks)
        {
            using var lab = new Lab(backend, Text("--project"));
            lab.Quality = Enum.TryParse<PictureQuality>(Text("--quality"), true, out var quality) ? quality : lab.Quality;
            lab.Air = Text("--air") ?? "";
            LookPictures.Longest = Number("--longest", 60);
            LookPictures.Take(lab, looks, Text("--level"), Text("--look"), Text("--view"), Number("--pieces", 100_000), Text("--cut"), args.Contains("--hidden"), Text("--select"), Text("--from"));
            return 0;
        }

        if (Text("--edges") is { } edges)
        {
            using var lab = new Lab(backend);
            EdgePictures.Take(lab, edges, Text("--look") ?? "sketch,lines,materials");
            return 0;
        }

        if (Text("--turn") is { } turn)
        {
            using var lab = new Lab(backend, Text("--project"));
            lab.Air = Text("--air") ?? "";
            EdgePictures.Turn(lab, turn, Text("--look") ?? "sketch", Number("--frames", 200), Text("--level"), Text("--from"), args.Contains("--refined"));
            return 0;
        }

        if (args.Contains("--white"))
        {
            using var lab = new Lab(backend);
            return LookPictures.CheckWhite(lab);
        }

        if (Text("--light") is { } check)
        {
            return LightChecks.Run(backend, check, Text("--films"));
        }

        if (args.Contains("--tint"))
        {
            using var lab = new Lab(backend);
            return LookPictures.CheckTint(lab, Text("--tint"));
        }

        if (Text("--script-pictures") is { } scripts)
        {
            ScriptMaterials.Pictures(backend, scripts, Text("--look") ?? "materials,sketch");
            return 0;
        }

        if (args.Contains("--script-times"))
        {
            ScriptMaterials.Times(backend, Number("--frames", 40));
            return 0;
        }

        if (args.Contains("--surfaces"))
        {
            using var lab = new Lab(backend);
            return Surfaces.Compare(lab);
        }

        if (args.Contains("--times"))
        {
            Measure.Looks(backend, Text("--project"), Text("--level"), Number("--pieces", 100_000), Number("--frames", 40), Text("--look"), args.Contains("--cut"), Text("--from"), Text("--air") ?? "", args.Contains("--moving"), args.Contains("--short"));
            return 0;
        }

        if (args.Contains("--walk"))
        {
            WalkTimes.Run(backend, Number("--pieces", 100_000), Number("--frames", 200));
            return 0;
        }

        if (args.Contains("--repeats"))
        {
            RepeatTimes.Run(backend, Number("--repeats", 1000), Number("--frames", 60));
            return 0;
        }

        if (args.Contains("--ground"))
        {
            GroundTimes.Run(backend, Number("--ground", 1000));
            return 0;
        }

        if (Text("--film") is { } film)
        {
            Film.Take(backend, film);
            return 0;
        }

        if (args.Contains("--writing"))
        {
            WritingTimes.Run(backend, Number("--pieces", 5000), Number("--operations", 25), Number("--frames", 100));
            return 0;
        }

        if (args.Contains("--notes"))
        {
            NoteTimes.Run(backend, Number("--pieces", 20_000), Text("--project"), Text("--level"));
            return 0;
        }

        if (args.Contains("--kept"))
        {
            KeptTimes.Run(backend, Number("--pieces", 20_000), Number("--seconds", 9), args.Contains("--rehearsed"));
            return 0;
        }

        if (args.Contains("--solids"))
        {
            SolidTimes.Run(backend, Number("--times-each", 30));
            return 0;
        }

        if (args.Contains("--commands"))
        {
            CommandTimes.Run(backend, Number("--pieces", 5000), Text("--only"), args.Contains("--draw"));
            return 0;
        }

        Measure.Run(backend, Text("--scene") ?? "forest", Number("--pieces", 100_000), Number("--each", 1000), Number("--forms", 8), Number("--frames", 40), Text("--save"), Text("--look"));
        return 0;

        string? Text(string name)
        {
            var at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        int Number(string name, int otherwise)
        {
            return Text(name) is { } text ? int.Parse(text.Replace("_", "")) : otherwise;
        }
    }
}
