//
// LookPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>One picture of every look from every side.</summary>
internal static class LookPictures
{
    private static readonly Vector2 Size = new(900, 600);

    public static void Take(Lab lab, string folder, string? level, string? only)
    {
        Directory.CreateDirectory(folder);
        if (level != null)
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

                Pictures.Save(lab, picture, Path.Combine(folder, $"{look}-{kind}.png"));
            }
        }
    }
}
