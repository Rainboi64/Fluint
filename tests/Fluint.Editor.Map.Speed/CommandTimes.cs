//
// CommandTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;

namespace Fluint.Editor.Map.Speed;

/// <summary>How long commands take, and for how long each of them keeps the main thread, so that no picture can be drawn.</summary>
internal static class CommandTimes
{
    private static readonly string Engine = Path.Combine("tests", "Fluint.Editor.Map.Speed", "levels", "v-engine.json");

    private static readonly (string Name, object Arguments)[] OnMachines =
    [
        ("machine-status", new { }), ("machine-read", new { joint = "crank" }), ("machine-axes", new { @object = "crankshaft" }), ("machine-drive", new { joint = "crank", to = 90 }),
        ("machine-drive", new { joint = "crank", to = 7200 }), ("machine-stop", new { }), ("machine-run", new { to = 4 }), ("machine-run", new { to = 60 }), ("machine-stop", new { }),
        ("machine-check", new { seconds = 4, looks = 48 }), ("machine-check", new { seconds = 4, looks = 96 }), ("machine-drive", new { joint = "crank", to = 360_000 }), ("machine-run", new { to = 1200 })
    ];

    private static readonly (string Name, object Arguments)[] OnLevels =
    [
        ("level", new { }), ("level-describe", new { }), ("level-describe", new { problems = true }), ("level-describe", new { full = true }), ("level-in-box", new { min = new[] { -1000, -1000, -1000 }, max = new[] { 1000, 1000, 1000 } }),
        ("level-in-box", new { min = new[] { 0, 0, 0 }, max = new[] { 20, 20, 20 } }), ("level-raycast", new { from = new[] { -500, 1, 0 }, direction = new[] { 1, 0, 0 } }),
        ("level-picture", new { view = "top" }), ("level-picture", new { view = "perspective" }), ("level-export", new { overwrite = true }), ("level-history", new { }),
        ("level-save", new { file = "speed", overwrite = true }), ("level-open", new { level = "speed", reload = true }), ("machine-status", new { }), ("machine-check", new { seconds = 0 }),
        ("script-objects", new { }), ("script-values", new { }), ("materials", new { }),
        ("level-edit", new { operations = new { op = "create_box", name = "one-more", min = new[] { 0, 50, 0 }, max = new[] { 1, 51, 1 } } }),
        ("level-edit", new { operations = new { op = "repeat", name = "many", objects = new[] { "one-more" }, kind = "row", count = 1000, step = new[] { 2, 0, 0 } } }), ("level-close", new { discard = true })
    ];

    /// <param name="backend">Metal, GL33 or VK.</param>
    /// <param name="pieces">So many blocks by hand, or 0 for the engine.</param>
    /// <param name="only">Only commands with this in their name.</param>
    /// <param name="isDrawing">Draws the level all the time, as a window does, and says how long the pictures take meanwhile.</param>
    public static void Run(string backend, int pieces, string? only, bool isDrawing)
    {
        using var lab = new Lab(backend);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        if (pieces > 0)
        {
            Scenes.Blocks(lab.Document, pieces);
        }
        else
        {
            lab.Do(File.ReadAllText(Engine));
        }

        lab.Workspace.Documents.Add(lab.Document);
        lab.Workspace.Current = lab.Document;
        Console.WriteLine($"{(pieces > 0 ? $"{pieces:#,0} blocks" : $"an engine, {lab.Get<IMachines>().Inspect(lab.Document).Joints.Count} joints, {lab.Get<IMachines>().Inspect(lab.Document).Parts} parts")}, {Environment.ProcessorCount} cores"
#if DEBUG
                          + ", debug build"
#endif
        );
        Console.WriteLine($"  {"command",-34}{"all of it",12}{"the main thread, at once",28}");
        var box = lab.Document.Bounds()!.Value;
        var size = new Vector2(1600, 900);
        var view = new MapView(LevelView.Perspective, new MapView(LevelView.Perspective, new LevelCamera(box.Center + new Vector3(10, 10, 14), box.Center, 50), size).Framing(box), size);
        var pictures = new List<double>();
        var (gateway, dispatcher) = (lab.Get<ICommandGateway>(), lab.Get<IMainThreadDispatcher>());
        using var pump = dispatcher.BindToCurrentThread();
        if (isDrawing)
        {
            for (var i = 0; i < 400; i++)
            {
                Turn();
                if (i == 100)
                {
                    pictures.Clear(); // The first ones make everything ready.
                }
            }

            Say("nothing");
        }

        foreach (var (name, arguments) in (pieces > 0 ? OnLevels : OnMachines).Where(one => only == null || one.Name.Contains(only, StringComparison.Ordinal)))
        {
            var (start, longest) = (Stopwatch.GetTimestamp(), TimeSpan.Zero);
            var call = Task.Run(() => gateway.Invoke(CommandCaller.Agent("speed", "1"), name, JsonSerializer.SerializeToElement(arguments)));
            while (!call.IsCompleted)
            {
                var took = Turn();
                longest = took > longest ? took : longest;
            }

            var text = $"{name} {string.Join(' ', JsonSerializer.SerializeToElement(arguments).EnumerateObject().Where(value => value.Value.ValueKind != JsonValueKind.Object).Select(value => value.Value.ToString()))}";
            Console.WriteLine($"  {(text.Length > 33 ? text[..33] : text),-34}{Stopwatch.GetElapsedTime(start).TotalMilliseconds,9:0.0} ms{longest.TotalMilliseconds,25:0.0} ms  {FirstLine(call.Result)}");
            Say("meanwhile");
        }

        // One frame of a window: first what other threads want, and then the picture.
        TimeSpan Turn()
        {
            var start = Stopwatch.GetTimestamp();
            pump.RunPending();
            var took = Stopwatch.GetElapsedTime(start);
            if (isDrawing && lab.Workspace.Current is { } shown)
            {
                lab.Get<ILevelRunner>().Follow(shown);
                lab.Draw(new MapView(LevelView.Perspective, view.Camera with { Zoom = 50 + pictures.Count % 2 * 0.01f }, size), 2);
                lab.Finish();
                pictures.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            Thread.Sleep(1);
            return took;
        }

        void Say(string name)
        {
            if (pictures.Count > 0)
            {
                pictures.Sort();
                Console.WriteLine($"    {name}: {pictures.Count} pictures, middle {pictures[pictures.Count / 2]:0.0} ms, 95% {pictures[pictures.Count * 95 / 100]:0.0} ms, longest {pictures[^1]:0.0} ms");
                pictures.Clear();
            }
        }
    }

    private static string FirstLine(CommandResult result)
    {
        var line = (result.Message ?? "").Split('\n').FirstOrDefault() ?? "";
        return $"{(result.Status == CommandStatus.Success ? "" : "FAILED ")}{(line.Length > 90 ? line[..90] : line)}";
    }
}
