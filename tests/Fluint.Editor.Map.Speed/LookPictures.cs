//
// LookPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Speed;

/// <summary>One picture of every look from every side.</summary>
internal static class LookPictures
{
    private static readonly Vector2 Size = new(900, 600);

    public static void Take(Lab lab, string folder, string? level, string? only)
    {
        Directory.CreateDirectory(folder);
        if (level?.EndsWith(".json", StringComparison.Ordinal) == true)
        {
            // Operations, as for level-edit.
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            lab.Do(File.ReadAllText(level));
        }
        else if (level != null)
        {
            lab.Restart(lab.Get<ILevelDocuments>().Open(level));
        }
        else
        {
            lab.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "levels", "two-rooms.json")));
        }

        lab.Get<IPrefabs>().Update(lab.Document, TimeSpan.MaxValue);
        var bounds = lab.Document.Bounds()!.Value;
        foreach (var look in lab.Looks.Select(entry => entry.Name).Prepend(ViewLooks.Materials).Where(name => only == null || only.Split(',').Contains(name)))
        {
            lab.Look = look;
            foreach (var kind in Enum.GetValues<LevelView>())
            {
                var direction = new Vector3(0.75f, 0.55f, 1.1f) * bounds.Size.Length();
                var view = new MapView(kind, kind == LevelView.Perspective ? new LevelCamera(bounds.Center + direction, bounds.Center, 50) : new LevelCamera(bounds.Center, bounds.Center, 1), Size);
                view = new MapView(kind, view.Framing(bounds), Size);
                if (kind == LevelView.Perspective)
                {
                    view = new MapView(kind, view.ZoomedAt(Size / 2, 0.62f), Size);
                }

                TextureView picture = null!;
                for (var i = 0; i < 40; i++)
                {
                    picture = lab.Draw(view, 2);
                    Thread.Sleep(3);
                }

                Save(lab, picture, Path.Combine(folder, $"{look}-{kind}.png"));
            }
        }
    }

    /// <summary>On the colour of the pane, as in the editor.</summary>
    public static void Save(Lab lab, TextureView view, string file)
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

        File.WriteAllBytes(file, lab.Get<ILevelViewRenderer>().ToPng(new LevelImage(view.Width, view.Height, pixels, [])));
    }
}
