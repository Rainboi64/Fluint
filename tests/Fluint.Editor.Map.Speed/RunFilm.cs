//
// RunFilm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Editor.Map.Speed;

/// <summary>Pictures of a level that runs, one after the other. They are exact steps of its own clock, however long each takes.</summary>
internal static class RunFilm
{
    /// <param name="lab">Where the level is drawn.</param>
    /// <param name="folder">Where the pictures go: 0000.png, 0001.png and so on.</param>
    /// <param name="level">A file of the project, or operations as JSON.</param>
    /// <param name="seconds">How long it runs.</param>
    /// <param name="rate">Pictures per second.</param>
    /// <param name="near">How much larger the level is than when all of it just fits, so that 1 is all of it.</param>
    /// <param name="held">
    ///     Scripts that are held as a brush meanwhile. "plant" goes round over the ground once. With the seconds from which and to which, as in "clouds@2-8,asteroids@9-12",
    ///     each goes from the west to the east through the front half.
    /// </param>
    /// <param name="followed">The name of an object that the view goes along with, always from the same side. <paramref name="near" /> counts as without it.</param>
    /// <param name="air">What is shown of the air, as in "arrows,smoke".</param>
    public static void Take(Lab lab, string folder, string level, int seconds, int rate, float near, string? held = null, string? followed = null, string? air = null)
    {
        Directory.CreateDirectory(folder);
        LookPictures.Open(lab, level, 0);
        var (view, bounds, grounds) = ViewOf(lab, near);
        var brushes = (held ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(text =>
        {
            var parts = text.Split('@', '-');
            return (Path: parts[0], From: parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 0, To: parts.Length > 2 ? double.Parse(parts[2], CultureInfo.InvariantCulture) : seconds);
        }).ToList();
        var runner = lab.Get<ILevelRunner>();
        var map = air == null ? null : MapOver(lab, Enum.Parse<AirMarks>(air, true));
        var (looks, draws) = (new Stopwatch(), new Stopwatch());
        var along = followed == null ? default : lab.Document.FindByName(followed).Single();
        for (var i = 0; i <= seconds * rate; i++)
        {
            if (i > 0)
            {
                var time = i / (double)rate;
                foreach (var brush in brushes.Where(brush => time >= brush.From && time <= brush.To))
                {
                    var isRound = !held!.Contains('@', StringComparison.Ordinal);
                    var (sine, cosine) = MathF.SinCos(isRound ? MathF.Tau * i / (seconds * rate) : MathF.PI * (0.9f - 0.8f * (float)((time - brush.From) / Math.Max(brush.To - brush.From, 0.001))));
                    var place = new Vector3(bounds.Center.X + bounds.Size.X * 0.33f * cosine, 0, bounds.Center.Z + bounds.Size.Z * 0.33f * sine);
                    place = grounds.Count > 0 ? grounds[0].Under(place)!.Value.Position : place;
                    lab.Get<ILevelScripts>().Hold(lab.Document, ScriptFiles.PathFor(brush.Path), PropertyMap.Empty, new ScriptSignal(ScriptSignal.Held) { Place = Pose.At(place), Size = 1, Number = 1 });
                }

                runner.Update(lab.Document); // Otherwise it would begin again, and only the picture would tell.
                if (lab.Document.Motion.Message is { } message)
                {
                    throw new InvalidOperationException(message);
                }

                runner.RunTo(lab.Document, time);
            }

            if (followed != null)
            {
                var middle = lab.Document.Motion.PartOf(along) is { } part ? part.Middle.ToVector3() : lab.Document.BoundsOf(along)!.Value.Center;
                view = new MapView(LevelView.Perspective, new LevelCamera(middle + view.Camera.Position - view.Camera.Target, middle, view.Camera.Zoom), view.Size);
            }

            LookPictures.Save(lab, lab.Draw(view, 1), Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{i:0000}.png")), pixels =>
            {
                looks.Start();
                map?.Update(new ScriptedInput(), 1.0 / rate, null, true);
                looks.Stop();
                draws.Start();
                map?.Draw(new PixelPainter(view, pixels));
                draws.Stop();
            });
        }

        if (map != null)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"All of the editor with the air: {looks.Elapsed.TotalMilliseconds / (seconds * rate + 1):0.00} ms for each picture, and {draws.Elapsed.TotalMilliseconds / (seconds * rate + 1):0.00} ms to draw the marks, most of it for the points of the film"));
        }

        // What there is at the end, for whoever looks for a mistake in a script.
        foreach (var kind in lab.Get<ILevelScripts>().Inspect(lab.Document).Actors.GroupBy(actor => actor.Script))
        {
            Console.WriteLine($"{kind.Count(),4} × {kind.Key}: {string.Join(", ", kind.First().Variables.Select(variable => $"{variable.Name} = {variable.Value}"))}{string.Concat(kind.First().Problems.Select(problem => $" {problem.Message}"))}");
        }
    }

    // The editor with the marks of all modules, over the same level.
    private static MapController MapOver(Lab lab, AirMarks air)
    {
        lab.Workspace.Documents.Add(lab.Document);
        lab.Workspace.Current = lab.Document;
        IReadOnlyList<IMapOverlay> overlays = [.. lab.Packet.GetInstances<IMapOverlay>()];
        var map = new MapController(lab.Workspace, lab.Get<ILevelEditor>(), lab.Get<ILevelDocuments>(), lab.Get<ISolidTriangulator>(), () => []) { Overlays = () => overlays };
        map.State.Air = air;
        return map;
    }

    // From the south and above, with the first ground in the middle when there is one.
    private static (MapView View, LevelBounds Bounds, List<HeightField> Grounds) ViewOf(Lab lab, float near)
    {
        var size = new Vector2(960, 540);
        var grounds = new List<HeightField>();
        foreach (var row in lab.Document.Registry.View<HeightSurface>())
        {
            grounds.Add(lab.Document.Values.SurfaceOf(row.Entity)!);
        }

        var bounds = grounds.Count > 0 ? grounds[0].Bounds : lab.Document.Bounds()!.Value;
        var view = new MapView(LevelView.Perspective, new LevelCamera(bounds.Center + new Vector3(-0.25f, 0.5f, 1) * bounds.Size.Length(), bounds.Center, 40), size);
        view = new MapView(LevelView.Perspective, view.Framing(bounds), size);
        view = new MapView(LevelView.Perspective, view.ZoomedAt(size / 2, 1 / near), size);
        return (view, bounds, grounds);
    }

    /// <summary>Lets a level play, keeps what came of it, and looks at it after each step a person can take then. Says how long each takes, and how many points of the picture are other than they were.</summary>
    /// <param name="lab">With a project that may be written to.</param>
    /// <param name="folder">Where the pictures go.</param>
    /// <param name="level">A file of the project, or operations as JSON.</param>
    /// <param name="seconds">How long it plays before.</param>
    /// <param name="near">As for <see cref="Take" />.</param>
    public static void Keep(Lab lab, string folder, string level, int seconds, float near)
    {
        Directory.CreateDirectory(folder);
        LookPictures.Open(lab, level, 0);
        var (view, _, _) = ViewOf(lab, near);
        var (runner, scripts, editor) = (lab.Get<ILevelRunner>(), lab.Get<ILevelScripts>(), lab.Get<ILevelEditor>());
        var clock = new Stopwatch();
        var before = Picture("1-before", null);
        Did("play", () => runner.RunTo(lab.Document, seconds));
        if (lab.Document.Motion.Message is { } message)
        {
            throw new InvalidOperationException(message);
        }

        var playing = Picture("2-playing", null);
        var count = Time("count", () => KeepRequest.Count(lab.Document, scripts));
        Console.WriteLine($"         {count.Things} things, {count.Values} values");
        Did("keep", () => lab.Do(KeepRequest.For(lab.Document, scripts)));
        Did("stop", () => runner.Stop(lab.Document));
        Picture("3-kept", playing);
        Did("undo", () => editor.Undo(lab.Session));
        Picture("4-undone", before);
        Did("redo", () => editor.Redo(lab.Session));
        Picture("5-redone", playing);
        var file = "levels/kept.level";
        Did("save", () => lab.Get<ILevelDocuments>().Save(lab.Document, file, true));
        lab.Restart(Time("open", () => lab.Get<ILevelDocuments>().Open(file)));
        Picture("6-opened", playing);
        foreach (var group in lab.Document.Objects().Where(entity => lab.Document.KindOf(entity) == LevelObjectKind.Group))
        {
            Console.WriteLine($"         {lab.Document.NameOf(group)}: {string.Join(", ", lab.Document.MembersOf(group).Select(lab.Document.NameOf).Take(4))}, … {lab.Document.MembersOf(group).Count()} in all");
        }

        Did("again", () => runner.RunTo(lab.Document, 2));
        Picture("7-playing-again", null);
        var again = KeepRequest.Count(lab.Document, scripts);
        Console.WriteLine($"         {again.Things} things, {again.Values} values, {lab.Document.Motion.Message ?? "no problem"}");
        runner.Stop(lab.Document);

        T Time<T>(string what, Func<T> work)
        {
            clock.Restart();
            var result = work();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{what,-8} {clock.Elapsed.TotalMilliseconds,8:0.0} ms"));
            return result;
        }

        byte[] Picture(string name, byte[]? like)
        {
            // Images and materials that are scripts come from other threads. To wait until nothing changes would take for ever with a sea that moves.
            var drawn = lab.Draw(view, 1);
            for (var waited = Stopwatch.StartNew(); waited.ElapsedMilliseconds < (like == null ? 2000 : 500); drawn = lab.Draw(view, 1))
            {
                lab.Finish();
                Thread.Sleep(20);
            }

            var pixels = lab.Read(drawn);
            LookPictures.Save(lab, drawn, Path.Combine(folder, $"{name}.png"));
            if (like != null)
            {
                var other = Enumerable.Range(0, pixels.Length / 4).Count(i => Enumerable.Range(i * 4, 3).Any(at => Math.Abs(pixels[at] - like[at]) > 8));
                Console.WriteLine($"         {name}: {other} of {pixels.Length / 4} points are other than before");
            }

            return pixels;
        }

        void Did(string what, Action work)
        {
            Time(what, () =>
            {
                work();
                return 0;
            });
        }
    }

    /// <summary>Makes a level as a person would: does something, lets it play for a moment, keeps what came of it, and goes on.</summary>
    /// <param name="lab">With the project.</param>
    /// <param name="first">Operations as JSON.</param>
    /// <param name="seconds">How long it plays after them.</param>
    /// <param name="then">Operations for what was kept.</param>
    /// <param name="file">Where the level goes, in the project.</param>
    public static void Make(Lab lab, string first, double seconds, string then, string file)
    {
        LookPictures.Open(lab, first, 0);
        lab.Get<ILevelRunner>().RunTo(lab.Document, seconds);
        lab.Do(KeepRequest.For(lab.Document, lab.Get<ILevelScripts>()));
        lab.Get<ILevelRunner>().Stop(lab.Document);
        lab.Do(File.ReadAllText(then));
        lab.Get<ILevelDocuments>().Save(lab.Document, file, true);
    }
}
