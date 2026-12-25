//
// ScriptMaterials.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Text;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Speed;

/// <summary>Materials that a script calculates: pictures of the samples, and what they cost.</summary>
internal static class ScriptMaterials
{
    private static readonly Vector2 Size = new(900, 600);

    private static IEnumerable<(string Name, string Text)> Samples =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "samples", "materials", "materials"), "*.script").Order(StringComparer.Ordinal).Select(file => (Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)));

    /// <summary>Every sample on a floor, a block, a step and something round, in every look that is asked for. One that moves is drawn twice.</summary>
    public static void Pictures(string backend, string folder, string looks)
    {
        Directory.CreateDirectory(folder);
        foreach (var (name, text) in Samples)
        {
            using var lab = new Lab(backend);
            Write(lab, name, text);
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            lab.Do($$"""
                     [{"op":"create_box","name":"ground","min":[-6,-1.2,-6],"max":[6,-0.8,6],"material":"plaster"},
                      {"op":"create_box","name":"floor","min":[-2.5,-0.8,-2.5],"max":[2.5,0,2.5],"material":"{{name}}"},
                      {"op":"create_box","name":"block","min":[-1.6,0,-1.6],"max":[0.2,1.5,0.2],"material":"{{name}}"},
                      {"op":"create_box","name":"step","min":[0.2,0,-1.6],"max":[1.4,0.5,0.2],"material":"{{name}}"},
                      {"op":"create_cylinder","name":"round","min":[0.5,0,0.6],"max":[1.7,0.9,1.8],"sides":32,"axis":"y","material":"{{name}}"}]
                     """);
            foreach (var look in looks.Split(','))
            {
                lab.Look = look;
                var view = new MapView(LevelView.Perspective, new LevelCamera(new Vector3(3.4f, 3.1f, 5.2f), new Vector3(0, 0.2f, 0), 45), Size);
                var picture = Ready(lab, view);
                LookPictures.Save(lab, picture, Path.Combine(folder, $"{name.Replace(' ', '-')}-{look}.png"));
                if (look == ViewLooks.Materials && lab.Get<IMaterialScripts>().Load(name)!.Shader.UsesTime)
                {
                    Thread.Sleep(800);
                    LookPictures.Save(lab, lab.Draw(view, 2), Path.Combine(folder, $"{name.Replace(' ', '-')}-{look}-later.png"));
                }
            }
        }
    }

    /// <summary>One 3D view full of blocks with simple materials, and then with more and more that a script calculates.</summary>
    public static void Times(string backend, int frames)
    {
        Console.WriteLine($"{backend}, 400 blocks with 100 materials that fill a 3D view of {Size.X * 2}x{Size.Y * 2} in Render");
        Console.WriteLine($"  {"",-34}{"processor",11}{"card",9}{"both",9}   until all are drawn / longest picture meanwhile / in .NET / shaders");
        Run("no script", 0, 0);
        Run("100 materials with an image", 0, 0, true);
        Run("10 materials, 1 script", 10, 1);
        Run("100 materials, 1 script", 100, 1);
        Run("10 materials, 10 scripts", 10, 10);
        Run("100 materials, 100 scripts", 100, 100);
        return;

        void Run(string title, int calculated, int scripts, bool hasImages = false)
        {
            using var lab = new Lab(backend);
            var steel = Samples.First(sample => sample.Name == "rusty steel").Text;
            for (var i = 0; i < scripts; i++)
            {
                Write(lab, $"script {i}", steel.Replace("\"size\":0.3", FormattableString.Invariant($"\"size\":{0.3 + i * 0.001}")), "scripts");
            }

            for (var i = 0; i < 100; i++)
            {
                Write(lab, $"m{i}", i < calculated
                    ? $$$"""{"fluint_material": 1, "surface": {"script": "scripts/script {{{i % scripts}}}.script"}, "settings": {"Rust": {{{FormattableString.Invariant($"{i % 10 / 10.0}")}}}}}"""
                    : $$$"""{"fluint_material": 1, "surface": {"color": "#a0{{{i:00}}}80", {{{(hasImages ? "\"image\": \"textures/brick.png\", " : "")}}}"roughness": 0.4, "metalness": 0.5}}""", ending: "material");
            }

            if (hasImages)
            {
                lab.Get<IVirtualFileSystem>().Write("textures/brick.png", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", "materials", "textures", "brick.png")));
            }

            lab.Do("[" + string.Join(',', Enumerable.Range(0, 400).Select(i => $$"""{"op":"create_box","min":[{{i % 20}},{{i / 20}},0],"max":[{{i % 20 + 1}},{{i / 20 + 1}},{{1 + i % 3}}],"material":"m{{i % 100}}"}""")) + "]");
            lab.Look = ViewLooks.Materials;
            var bounds = lab.Document.Bounds()!.Value;
            lab.Draw(View(0), 2);
            var clock = Stopwatch.StartNew();
            var net = clock.Elapsed;
            var longest = 0.0;
            var library = lab.Get<IMaterialScripts>();
            var isMade = false;
            do
            {
                var start = Stopwatch.GetTimestamp();
                lab.Draw(View(0), 2);
                longest = Math.Max(longest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (!isMade && Enumerable.Range(0, calculated).All(i => library.Find($"m{i}") != null))
                {
                    (isMade, net) = (true, clock.Elapsed);
                }

                Thread.Sleep(2);
            } while (!isMade || lab.Renderer.LookPipelines.IsCompiling || lab.Renderer.Textures.Scripts.Count() < calculated);

            var all = clock.Elapsed;
            if (hasImages)
            {
                Thread.Sleep(300); // Read beside the window.
            }

            for (var i = 0; i < 20; i++)
            {
                lab.Draw(View(i), 2);
            }

            var (cpu, gpu, both) = (new List<double>(), new List<double>(), new List<double>());
            for (var i = 0; i < frames; i++)
            {
                lab.Finish();
                var (before, start) = (lab.GpuMilliseconds, Stopwatch.GetTimestamp());
                lab.Draw(View(i + 1), 2);
                cpu.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                lab.Finish();
                both.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                gpu.Add(lab.GpuMilliseconds - before);
            }

            Console.WriteLine($"  {title,-34}{Middle(cpu),8:0.00} ms{Middle(gpu),6:0.0} ms{Middle(both),6:0.0} ms   {(calculated == 0 ? "" : $"{all.TotalMilliseconds:0} ms / {longest:0} ms / {net.TotalMilliseconds:0} ms / {lab.Renderer.LookPipelines.ScriptCount}")}");

            MapView View(int step)
            {
                var middle = bounds.Center + new Vector3(step * 0.01f, 0, 0);
                return new MapView(LevelView.Perspective, new LevelCamera(middle + new Vector3(2, 2, 16), middle, 50), Size);
            }
        }

        static double Middle(List<double> times)
        {
            times.Sort();
            return times[times.Count / 2];
        }
    }

    private static TextureView Ready(Lab lab, MapView view)
    {
        var clock = Stopwatch.StartNew();
        TextureView picture;
        do
        {
            picture = lab.Draw(view, 2);
            Thread.Sleep(5);
        } while ((lab.Renderer.Textures.Scripts.All(script => script.Last == null) || lab.Renderer.LookPipelines.IsCompiling) && clock.ElapsedMilliseconds < 4000);

        for (var i = 0; i < 5; i++)
        {
            picture = lab.Draw(view, 2);
        }

        return picture;
    }

    private static void Write(Lab lab, string name, string text, string folder = MaterialFiles.Folder, string ending = "script")
    {
        lab.Get<IVirtualFileSystem>().Write($"{folder}/{name}.{ending}", Encoding.UTF8.GetBytes(text));
    }
}
