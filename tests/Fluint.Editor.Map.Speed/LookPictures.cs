//
// LookPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Speed;

/// <summary>One picture of every look from every side.</summary>
internal static class LookPictures
{
    /// <summary>How long a picture may get better, in seconds.</summary>
    public static double Longest { get; set; } = 60;

    private static readonly Vector2 Size = new(900, 600);

    public static void Take(Lab lab, string folder, string? level, string? only, string? views, int pieces, string? cut = null, bool showsHidden = false, string? selected = null, string? from = null)
    {
        lab.ShowsHidden = showsHidden;
        Directory.CreateDirectory(folder);
        Open(lab, level, pieces);
        var bounds = lab.Document.Bounds()!.Value;
        // As "y 1.3" or, with the other side cut away, "-y 1.3".
        ViewSection? section = cut?.Split(' ') is [var side, var position] && Enum.TryParse<LevelAxis>(side.TrimStart('-'), true, out var across)
            ? ViewSection.Through(across.ToVector() * float.Parse(position, CultureInfo.InvariantCulture), across.ToVector() * (side[0] == '-' ? -1 : 1)) : null;
        foreach (var look in lab.Looks.Select(entry => entry.Name).Where(name => only == null || only.Split(',').Contains(name)))
        {
            lab.Look = look;
            foreach (var kind in Enum.GetValues<LevelView>().Where(kind => views == null || views.Split(',').Any(name => LevelViews.TryParse(name, out var wanted) && wanted == kind)))
            {
                var direction = new Vector3(0.75f, 0.55f, 1.1f) * bounds.Size.Length();
                var view = new MapView(kind, kind == LevelView.Perspective ? new LevelCamera(bounds.Center + direction, bounds.Center, 50) : new LevelCamera(bounds.Center, bounds.Center, 1), Size);
                view = new MapView(kind, view.Framing(bounds), Size);
                if (kind == LevelView.Perspective)
                {
                    view = new MapView(kind, view.ZoomedAt(Size / 2, 0.62f), Size);
                }

                if (kind == LevelView.Perspective && from != null)
                {
                    view = new MapView(kind, CameraFrom(from), Size);
                }

                view = new MapView(kind, view.Camera, Size, section: section);
                TextureView picture = null!;
                for (var (i, images) = (0, -1); i < 40; i++)
                {
                    picture = lab.Draw(view, 2, selected == null ? null : [lab.Id(selected)]);
                    lab.Finish();
                    Thread.Sleep(3);
                    if (images != lab.Renderer.Textures.Version || lab.Scene.IsWaiting)
                    {
                        (i, images) = (0, lab.Renderer.Textures.Version); // Images and large shapes come one after the other, later when the computer is busy.
                    }
                }

                // Light from wall to wall is found little by little.
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var (rounds, gpu) = (0, lab.GpuMilliseconds);
                for (; lab.Renderer.IsRefining(view.Id) && clock.Elapsed.TotalSeconds < Longest; rounds++)
                {
                    picture = lab.Draw(view, 2, selected == null ? null : [lab.Id(selected)]);
                    lab.Finish();
                }

                if (lab.Renderer.Light.FromWalls is ({ } solids, { } faces))
                {
                    Console.WriteLine($"  {solids.Things.Count} solids in {solids.Bytes / 1e6:0.0} MB, {solids.Spacing} m apart, {solids.Things.Sum(thing => thing.Places)} places in {faces.Bytes / 1e6:0.0} MB, {faces.Lost} parts done again");
                }

                if (rounds > 0)
                {
                    Console.WriteLine($"  {look} {kind}: whole after {rounds} more pictures, {clock.Elapsed.TotalMilliseconds:0} ms, graphics card {(lab.GpuMilliseconds - gpu) / rounds:0.0} ms for each");
                }

                Save(lab, picture, Path.Combine(folder, $"{look}-{kind}.png"));
            }
        }
    }

    /// <summary>Six numbers: where the camera of a 3D view is, and what it looks at. A seventh is its angle of view in degrees, 50 when it is not there.</summary>
    public static LevelCamera CameraFrom(string text)
    {
        var numbers = text.Split(',').Select(number => float.Parse(number, CultureInfo.InvariantCulture)).ToArray();
        return new LevelCamera(new Vector3(numbers[0], numbers[1], numbers[2]), new Vector3(numbers[3], numbers[4], numbers[5]), numbers.Length > 6 ? numbers[6] : 50) { View = LevelView.Perspective };
    }

    /// <summary>Shows a level: a file of a project, operations as for level-edit in a file ending in .json, or the word forest. The sample house when nothing is said.</summary>
    public static void Open(Lab lab, string? level, int pieces)
    {
        OpenOnly(lab, level, pieces);
        if (lab.Air != "")
        {
            // Not as edits: those look for the files of prefabs, and a forest has none. A sun only when the level has none itself.
            if (!lab.Get<ILevelLights>().Of(lab.Document).HasOwnSun)
            {
                Add(LevelLighting.SunClass, new Pose(new Vector3(0, 30, 0), Pose.RotationFromDegrees(new Vector3(-40, 35, 0))));
            }

            Add(LevelLighting.SkyClass, Pose.At(new Vector3(2, 30, 0)));
            if (lab.Air == "mist")
            {
                Add(LevelLighting.MistClass, Pose.Identity);
            }
        }

        void Add(string kind, Pose pose)
        {
            var entity = lab.Document.Registry.Create();
            lab.Document.Registry.Set(entity, new ObjectName($"{kind} of the tool"));
            lab.Document.Registry.Set(entity, pose);
            lab.Document.Registry.Set(entity, new EntityClass(kind, PropertyMap.Empty));
        }
    }

    private static void OpenOnly(Lab lab, string? level, int pieces)
    {
        if (level == "forest")
        {
            Scenes.Forest(lab.Document, pieces, 1000, 8);
            return; // Its prefabs are only in the memory. Whoever looks for their files finds none.
        }
        else if (level?.EndsWith(".json", StringComparison.Ordinal) != false)
        {
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            lab.Do(File.ReadAllText(level ?? Path.Combine(AppContext.BaseDirectory, "samples", "levels", "two-rooms.json")));
        }
        else
        {
            lab.Show(lab.Get<ILevelDocuments>().Open(level));
        }

        lab.Get<IPrefabs>().Update(lab.Document);
    }

    /// <summary>
    ///     A white block in Materials, from three sides and without a sun of the level. Fluint adds no colour, so red, green and blue are the same
    ///     on each side. Returns 1 when they are not, or when the side is black or as bright as the screen can be.
    /// </summary>
    public static int CheckWhite(Lab lab)
    {
        lab.Do("""[{"op": "create_box", "name": "white", "min": [0, 0, 0], "max": [4, 4, 4], "material": "white"}, {"op": "set_material_color", "material": "white", "color": "#ffffff"}]""");
        lab.Look = ViewLooks.Materials;
        var bounds = lab.Document.Bounds()!.Value;
        var isWrong = false;
        foreach (var kind in new[] { LevelView.Top, LevelView.Front, LevelView.Left })
        {
            var view = new MapView(kind, new LevelCamera(bounds.Center, bounds.Center, 1), Size);
            view = new MapView(kind, view.Framing(bounds), Size);
            TextureView picture = null!;
            for (var i = 0; i < 40; i++)
            {
                picture = lab.Draw(view, 1);
                Thread.Sleep(3);
            }

            // Lines of the grid are thin, so what most of the pixels in the middle have is the wall.
            var pixels = lab.Read(picture);
            var (r, g, b) = Enumerable.Range(0, 60 * 60).Select(i => 4 * (((int)Size.Y / 2 - 30 + i / 60) * picture.Width + (int)Size.X / 2 - 30 + i % 60))
                .GroupBy(at => (pixels[at], pixels[at + 1], pixels[at + 2])).MaxBy(group => group.Count())!.Key;
            isWrong |= r != g || g != b || r is < 100 or > 254;
            Console.WriteLine($"{kind,-6} {r} {g} {b}");
        }

        return isWrong ? 1 : 0;
    }

    /// <summary>
    ///     Whether the tint of a selected block is everywhere on it and nowhere else: on a round block and on a wall, from near and from far, in every
    ///     look. A thin plate before the wall has to hide it. Returns 1 when something is wrong. With a folder, there is a picture of each look.
    /// </summary>
    public static int CheckTint(Lab lab, string? folder)
    {
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        // The last box is there so that the camera is always inside the level: then the depth buffer has the most to tell apart.
        lab.Do("""
            [{"op": "create_cylinder", "name": "round", "min": [0, 0, 0], "max": [6, 4, 6], "sides": 48, "material": "paint"},
             {"op": "create_box", "name": "wall", "min": [-400, -200, -8], "max": [400, 200, -7], "material": "paint"},
             {"op": "create_box", "name": "plate", "min": [-100, 100, -7], "max": [0, 200, -6.99], "material": "paint"},
             {"op": "create_box", "name": "behind", "min": [-1, 0, 150], "max": [1, 1, 151], "material": "paint"}]
            """);
        var isWrong = false;
        foreach (var look in lab.Looks.Where(entry => !entry.About.IsFinished).Select(entry => entry.Name))
        {
            lab.Look = look;
            var (all, missing, shining) = (0, 0, 0);
            for (var i = 0; i < 12; i++)
            {
                // Nothing but the round block is seen.
                var (x, z) = (3 + 4.1f * MathF.Cos(i * 0.7f), 3 + 4.1f * MathF.Sin(i * 0.7f));
                Compare(new Vector3(x, 2.2f, z), new Vector3(3, 2, 3), "round", ref missing);
            }

            foreach (var away in new[] { 0.5f, 2, 6, 30, 100 })
            {
                foreach (var aside in new[] { 0, 0.21f, 0.5f })
                {
                    Compare(new Vector3(-170, -90, away - 7), new Vector3(-170 + away * aside, -90, -7), "wall", ref missing);
                }
            }

            // The nearer, the less of the plate can be before it.
            foreach (var away in new[] { 0.5f, 2, 6, 30 })
            {
                Compare(new Vector3(-50, 150, away - 7), new Vector3(-50 + away * 0.21f, 150, -7), "wall", ref shining, true);
            }

            var hides = look is not ("wireframe" or "xray");
            isWrong |= missing > 0 || (hides && shining > 0);
            Console.WriteLine($"{look,-12} {missing} of {all} pixels without a tint{(hides ? $", {shining} through a plate" : "")}");
            if (folder is { } to && !to.StartsWith('-'))
            {
                Directory.CreateDirectory(to);
                var view = new MapView(LevelView.Perspective, new LevelCamera(new Vector3(12, 7, 13), new Vector3(3, 2, 3), 50), Size);
                Save(lab, lab.Draw(view, 2, [lab.Id("round")]), Path.Combine(to, $"tint-{look}.png"));
            }

            void Compare(Vector3 eye, Vector3 target, string selected, ref int count, bool isHidden = false)
            {
                var view = new MapView(LevelView.Perspective, new LevelCamera(eye, target, 50), new Vector2(300, 200));
                var before = Picture(view, null);
                var after = Picture(view, selected);
                for (var at = 0; at < before.Length; at += 4)
                {
                    all += isHidden ? 0 : 1;
                    count += before.AsSpan(at, 3).SequenceEqual(after.AsSpan(at, 3)) != isHidden ? 1 : 0;
                }
            }
        }

        return isWrong ? 1 : 0;

        byte[] Picture(MapView view, string? selected)
        {
            IReadOnlyCollection<StableId>? chosen = selected == null ? null : [lab.Id(selected)];
            TextureView picture = null!;
            for (var (i, images) = (0, -1); i < 3 || images != lab.Renderer.Textures.Version; i++)
            {
                images = lab.Renderer.Textures.Version;
                picture = lab.Draw(view, 1, chosen);
            }

            return lab.Read(picture);
        }
    }

    /// <summary>On the colour of the pane, as in the editor.</summary>
    /// <param name="lab">Where it was drawn.</param>
    /// <param name="view">The picture.</param>
    /// <param name="file">Where it goes.</param>
    /// <param name="mark">Draws something over it: gets red, green, blue and one more byte for each point.</param>
    public static void Save(Lab lab, TextureView view, string file, Action<byte[]>? mark = null)
    {
        var pixels = lab.Read(view);
        var pane = Palette.Rgb(new Palette(new ThemeValues()).Pane) * 255;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                pixels[i + channel] = (byte)Math.Min(255, pixels[i + channel] + pane[channel] * (255 - pixels[i + 3]) / 255);
            }

            pixels[i + 3] = 255;
        }

        mark?.Invoke(pixels);
        File.WriteAllBytes(file, lab.Get<ILevelViewRenderer>().ToPng(new LevelImage(view.Width, view.Height, pixels, [])));
    }
}
