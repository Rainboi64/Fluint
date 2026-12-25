//
// SolidTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Fluint.Layer.Levels;

namespace Fluint.Editor.Map.Speed;

/// <summary>Times what cuts and joins solids. An operation that this version does not have is left out.</summary>
internal static class SolidTimes
{
    private const string Wall = """{"op":"create_box","name":"a","min":[0,0,0],"max":[40,3,0.2]}""";
    private const string Window = """{"op":"subtract","objects":["a"],"min":[20.5,1,-1],"max":[21.2,2,1]}""";

    public static void Run(string backend, int times)
    {
        using var lab = new Lab(backend);
        Measure("a door in a wall", Wall, Window);
        Measure("a window in a wall that has 40", $"[{Wall},{Windows(40)}]", Window);
        Measure("a window in a wall that has 40, without saying which wall", $"[{Wall},{Windows(40)}]", Window.Replace("\"objects\":[\"a\"],", ""));
        Measure("40 windows, one after the other", Wall, $"[{Windows(40)}]");
        Measure("a round hole of 128 sides in a wall", Wall, Round(128, 1));
        Measure("a box out of a round body of 128 sides", Cylinder("a", "[0,0,0]", "[2,2,2]", "y"), """{"op":"subtract","objects":["a"],"min":[0.5,1,0.5],"max":[3,3,1.5]}""");
        Measure("a star of 40 corners out of a slab", """{"op":"create_box","name":"a","min":[-3,0,-3],"max":[3,0.3,3]}""", Round(40, 0.5));

        var pair = $"[{Cylinder("a", "[0,0,0]", "[2,4,2]", "y")},{Cylinder("b", "[-1,1,0.1]", "[3,2.8,1.9]", "x")}]";
        var boxes = """[{"op":"create_box","name":"a","min":[0,0,0],"max":[2,2,2]},{"op":"create_box","name":"b","min":[1,1,1],"max":[3,3,3]}]""";
        foreach (var operation in (string[])["join", "overlap", "subtract"])
        {
            var others = operation == "subtract" ? """ "objects":["a"],"with":["b"] """ : """ "objects":["a","b"] """;
            Measure($"{operation}, two boxes", boxes, $$"""{"op":"{{operation}}",{{others}}}""");
            Measure($"{operation}, two round bodies of 128 sides", pair, $$"""{"op":"{{operation}}",{{others}}}""");
        }

        var row = new StringBuilder("[");
        for (var i = 0; i < 50; i++)
        {
            row.Append(CultureInfo.InvariantCulture, $$"""{"op":"create_box","name":"r{{i}}","min":[{{i * 0.8}},0,0],"max":[{{i * 0.8 + 1}},{{1 + i % 3}},1]},""");
        }

        var names = string.Join(",", Enumerable.Range(0, 50).Select(i => $"\"r{i}\""));
        Measure("join, 50 boxes in a row", row.ToString().TrimEnd(',') + "]", $$"""{"op":"join","objects":[{{names}}]}""");
        return;

        void Measure(string what, string before, string operation)
        {
            var taken = new List<double>();
            for (var i = 0; i < times + 10; i++)
            {
                lab.Document = lab.Get<ILevelDocuments>().Create();
                var session = lab.Document.OpenSession("speed");
                var editor = lab.Get<ILevelEditor>();
                if (editor.ExecuteJson(session, before).Error is { } broken)
                {
                    throw new InvalidOperationException(broken.Message);
                }

                var watch = Stopwatch.StartNew();
                var result = editor.ExecuteJson(session, operation);
                watch.Stop();
                if (result.Error is { } error)
                {
                    Console.WriteLine($"{what,-62} {error.Code}: {error.Message}");
                    return;
                }

                if (i >= 10)
                {
                    taken.Add(watch.Elapsed.TotalMilliseconds);
                }
            }

            taken.Sort();
            Console.WriteLine($"{what,-62} {taken[taken.Count / 2],9:0.00} ms, the slowest {taken[^1]:0.00}");
        }
    }

    private static string Windows(int count)
    {
        return string.Join(",", Enumerable.Range(0, count).Select(i => string.Create(CultureInfo.InvariantCulture,
            $$"""{"op":"subtract","objects":["a"],"min":[{{i * 0.95 + 0.3 + (i >= 21 ? 1 : 0)}},1,-1],"max":[{{i * 0.95 + 0.9 + (i >= 21 ? 1 : 0)}},2,1]}""")));
    }

    private static string Cylinder(string name, string min, string max, string axis)
    {
        return $$"""{"op":"create_cylinder","name":"{{name}}","min":{{min}},"max":{{max}},"axis":"{{axis}}","sides":128}""";
    }

    // An outline with every other corner further in.
    private static string Round(int corners, double inner)
    {
        var points = string.Join(",", Enumerable.Range(0, corners).Select(i =>
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * i / corners);
            var size = i % 2 == 0 ? 1 : inner;
            return FormattableString.Invariant(corners == 40 ? $"[{cos * size * 2},0.3,{sin * size * 2}]" : (FormattableString)$"[{20 + cos * size},{1.5 + sin * size},0]");
        }));
        return $$"""{"op":"subtract","objects":["a"],"points":[{{points}}],"by":{{(corners == 40 ? "[0,-1,0]" : "[0,0,1]")}}}""";
    }
}
