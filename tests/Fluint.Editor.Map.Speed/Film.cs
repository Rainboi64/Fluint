//
// Film.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Threading;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Speed;

/// <summary>When the first operation of every call was complete.</summary>
public sealed class FilmTimes
{
    public ConcurrentQueue<long> Complete { get; } = [];
}

/// <summary>Plays the calls in <c>levels/house-calls.json</c>, written as fast as a real agent wrote its own.</summary>
public sealed class StandIn(FilmTimes times) : IChatAgent
{
    // 25 operations in 13.9 seconds were measured, which is about this many characters in a second.
    private const double Pace = 185;

    public string Name => "claude";

    public IReadOnlyList<string> Models => [];

    public async Task Answer(IAnswer answer, CancellationToken stop)
    {
        var random = new Random(4);
        await Task.Delay(1000, stop);
        using var calls = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "levels", "house-calls.json"), stop));
        foreach (var call in calls.RootElement.EnumerateArray())
        {
            var text = call.GetRawText();
            var first = text.IndexOf('}') + 1;
            using var draft = answer.Draft("level-edit");
            for (var at = 0; at < text.Length;)
            {
                var part = text[at..Math.Min(text.Length, at + random.Next(3, 23))];
                await Task.Delay(TimeSpan.FromSeconds(part.Length / Pace), stop);
                draft.Write(part);
                if (at < first && (at += part.Length) >= first)
                {
                    times.Complete.Enqueue(Stopwatch.GetTimestamp());
                }
                else if (at >= first)
                {
                    at += part.Length;
                }
            }

            await answer.Run("level-edit", text);
            await Task.Delay(700, stop);
        }
    }
}

/// <summary>Films one view while an agent builds.</summary>
internal static class Film
{
    private const int Width = 1280, Height = 720, PerSecond = 30;

    public static void Take(string backend, string folder)
    {
        Directory.CreateDirectory(folder);
        var times = new FilmTimes();
        using var lab = new Lab(backend, more: services =>
        {
            services.AddInstance(times);
            services.AddModule(typeof(StandIn));
        });
        lab.Workspace.Map.User = "You";
        lab.Workspace.Documents.Add(lab.Document);
        lab.Workspace.Current = lab.Document;
        using var pump = lab.Get<IMainThreadDispatcher>().BindToCurrentThread();
        var (chats, world, palette) = (lab.Get<IChats>(), lab.Workspace.Chats, new Palette(new ThemeValues()));
        var map = new MapController(lab.Workspace, lab.Get<ILevelEditor>(), lab.Get<ILevelDocuments>(), lab.Get<ISolidTriangulator>(), () => [], prefabs: lab.Get<IPrefabs>());
        var view = new MapView(LevelView.Perspective, new LevelCamera(new Vector3(15, 9, 23), new Vector3(4.5f, 2, 6), 45), new Vector2(Width, Height));
        using var ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg", ["-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{Width}x{Height}", "-r", $"{PerSecond}",
            "-i", "-", "-c:v", "libx264", "-crf", "12", "-preset", "ultrafast", Path.Combine(folder, "view.mp4")]) { RedirectStandardInput = true })!;
        using var over = new StreamWriter(Path.Combine(folder, "film.json"));

        StableId message;
        lock (world.Gate)
        {
            message = chats.Send(chats.Start("claude"), "Build me a small house with a fence.", []);
        }

        var (clock, delays, costs) = (Stopwatch.StartNew(), new List<double>(), new List<double>());
        var (count, isOver, last) = (0, false, 0);
        for (var frame = 0; !isOver || frame < last + PerSecond * 2; frame++)
        {
            var begin = Stopwatch.GetTimestamp();
            pump.RunPending();
            map.Scene.Update(map.Document);
            map.Others.Update(LevelWork.Now, 1.0 / PerSecond);
            map.Drafts.Update(map.Others.All);
            lab.Renderer.Update(map.Scene, palette, [], [], default);
            lab.Renderer.Show(map.Drafts.Ghosts, map.Drafts.Version);
            var picture = lab.Renderer.Draw(view, Vector2.One, 1, ViewLooks.Materials);
            lab.Finish();
            costs.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
            if (count == 0 && map.Drafts.Ghosts.Count > 0 && times.Complete.TryDequeue(out var complete))
            {
                delays.Add(Stopwatch.GetElapsedTime(complete).TotalMilliseconds);
            }

            count = map.Drafts.Ghosts.Count;
            ffmpeg.StandardInput.BaseStream.Write(Opaque(lab.Read(picture), palette));
            var paper = new Paper(view);
            map.Others.Draw(paper);
            Writing? writing;
            lock (world.Gate)
            {
                writing = world.ChildrenOf(message).Select(id => world.Get<Writing>(id)).FirstOrDefault(each => each != null);
                if (!isOver && !world.Has<Answering>(message))
                {
                    (isOver, last) = (true, frame);
                    Console.WriteLine($"  the answer took {clock.Elapsed.TotalSeconds:0.0} s, {map.Document.Objects().Count} objects, {world.Get<Failed>(message)?.Reason ?? "no failure"}, "
                                      + string.Join(", ", world.ChildrenOf(message).Select(id => world.Get<ToolCall>(id)?.State.ToString()).OfType<string>()));
                }
            }

            over.WriteLine(JsonSerializer.Serialize(new { writing = writing is { } text ? new { text.Label, text.Count } : null, count, objects = map.Document.Objects().Count, shapes = paper.Shapes }));
            var ahead = TimeSpan.FromSeconds((frame + 1.0) / PerSecond) - clock.Elapsed;
            if (ahead > TimeSpan.Zero)
            {
                Thread.Sleep(ahead);
            }
        }

        ffmpeg.StandardInput.Close();
        ffmpeg.WaitForExit();
        costs.Sort();
        Console.WriteLine($"  {costs.Count} pictures in {clock.Elapsed.TotalSeconds:0.0} s; one takes {costs[costs.Count / 2]:0.0} ms, slowest {costs[^1]:0.0}");
        Console.WriteLine($"  from the first complete operation of a call until it is drawn: {string.Join(", ", delays.Select(delay => $"{delay:0} ms"))}, at {PerSecond} pictures a second");
    }

    private static byte[] Opaque(byte[] pixels, Palette palette)
    {
        var pane = Palette.Rgb(palette.Pane) * 255;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                pixels[i + channel] = (byte)Math.Min(255, pixels[i + channel] + pane[channel] * (255 - pixels[i + 3]) / 255);
            }

            pixels[i + 3] = 255;
        }

        return pixels;
    }

    /// <summary>Notes what is drawn over the view.</summary>
    private sealed class Paper(MapView view) : IMapPainter
    {
        private static readonly ThemeValues Theme = new();

        public List<object[]> Shapes { get; } = [];

        public MapView View => view;

        public Vector2 Size => view.Size;

        public Vector2? Pointer => null;

        public bool IsHeld => false;

        public Vector2 Position => Vector2.Zero;

        public Vector2 Scale => Vector2.One;

        public void Line(Vector3 from, Vector3 to, CanvasColor color, float width = 1.5f)
        {
            if (view.TryToScreen(from, out var a) && view.TryToScreen(to, out var b))
            {
                Line(a, b, color, width);
            }
        }

        public void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f) => Add("line", color, 1, width, from.X, from.Y, to.X, to.Y);

        public void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false) => Add("rectangle", color, 1, 1, from.X, from.Y, to.X, to.Y);

        public void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color) => Add("triangle", color, 1, 0, a.X, a.Y, b.X, b.Y, c.X, c.Y);

        public void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false) => Add("fill", color, 1, 0, center.X - 4, center.Y - 4, center.X + 4, center.Y + 4);

        public void Label(Vector2 center, string text, CanvasColor color) => Add("text", color, 1, 13, center.X - WidthOf(text) / 2, center.Y - 7, text);

        public void Fill(Vector2 from, Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0) => Add("fill", color, opacity, rounding, from.X, from.Y, to.X, to.Y);

        public void Text(Vector2 at, string text, CanvasColor color, float size = 13) => Add("text", color, 1, size, at.X, at.Y, text);

        public float WidthOf(string text, float size = 13) => text.Length * size * 0.52f;

        public void Image(TextureView picture, Vector2 from, Vector2 to)
        {
        }

        private void Add(string kind, CanvasColor color, float opacity, float size, params object[] numbers)
        {
            Shapes.Add([kind, color.In(Theme), opacity * color.Opacity, size, .. numbers]);
        }
    }
}
