//
// RunFilm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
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
    /// <param name="level">Operations as JSON.</param>
    /// <param name="seconds">How long it runs.</param>
    /// <param name="rate">Pictures per second.</param>
    /// <param name="near">How much larger the level is than when all of it just fits, so that 1 is all of it.</param>
    /// <param name="held">A script that is held as a brush meanwhile and goes round over the ground, which is at height 0.</param>
    public static void Take(Lab lab, string folder, string level, int seconds, int rate, float near, string? held = null)
    {
        Directory.CreateDirectory(folder);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        lab.Do(File.ReadAllText(level));
        var size = new Vector2(960, 540);
        var bounds = lab.Document.Bounds()!.Value;
        var view = new MapView(LevelView.Perspective, new LevelCamera(bounds.Center + new Vector3(-0.25f, 0.5f, 1) * bounds.Size.Length(), bounds.Center, 40), size);
        view = new MapView(LevelView.Perspective, view.Framing(bounds), size);
        view = new MapView(LevelView.Perspective, view.ZoomedAt(size / 2, 1 / near), size);
        var runner = lab.Get<ILevelRunner>();
        for (var i = 0; i <= seconds * rate; i++)
        {
            if (i > 0)
            {
                if (held != null)
                {
                    var (sine, cosine) = MathF.SinCos(MathF.Tau * i / (seconds * rate));
                    var place = new Vector3(bounds.Center.X + bounds.Size.X * 0.33f * cosine, 0, bounds.Center.Z + bounds.Size.Z * 0.33f * sine);
                    lab.Get<ILevelScripts>().Hold(lab.Document, held, PropertyMap.Empty, new ScriptSignal(ScriptSignal.Held) { Place = Pose.At(place), Size = 1, Number = 1 });
                }

                runner.RunTo(lab.Document, i / (double)rate);
            }

            LookPictures.Save(lab, lab.Draw(view, 1), Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{i:0000}.png")));
        }
    }
}
