//
// EdgePictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>The same places of the same levels every time, where lines and edges are hard to draw: to compare them enlarged, and in motion.</summary>
internal static class EdgePictures
{
    private static readonly Vector2 Size = new(900, 600);

    private static readonly (string Name, Vector3 Eye, Vector3 Target, float Angle)[] Places =
    [
        ("round", new Vector3(-0.5f, 3.2f, 7), new Vector3(-1, 1.2f, 0), 45),
        ("gear", new Vector3(7, 3.6f, 2.2f), new Vector3(5.6f, 2.6f, -2), 40),
        ("railing", new Vector3(-14, 4, 16), new Vector3(1, 0.5f, -6), 40),
        ("horizon", new Vector3(3, 1.6f, 26), new Vector3(-6, 1.2f, -8), 50)
    ];

    /// <summary>One picture of every place.</summary>
    /// <param name="folder">Where they go.</param>
    /// <param name="looks">The names of looks, with commas.</param>
    public static void Take(Lab lab, string folder, string looks)
    {
        Directory.CreateDirectory(folder);
        Open(lab);
        foreach (var look in looks.Split(','))
        {
            lab.Look = look;
            foreach (var (name, eye, target, angle) in Places)
            {
                Save(new MapView(LevelView.Perspective, new LevelCamera(eye, target, angle), Size), $"{look}-{name}");
            }

            // As in a window with four of them.
            var bounds = lab.Document.Bounds()!.Value;
            foreach (var kind in new[] { LevelView.Top, LevelView.Front, LevelView.Left })
            {
                var view = new MapView(kind, new LevelCamera(bounds.Center, bounds.Center, 1), Size / 2);
                Save(new MapView(kind, view.Framing(bounds), Size / 2), $"{look}-four-{kind}".ToLowerInvariant());
            }
        }

        void Save(MapView view, string name)
        {
            TextureView picture = null!;
            for (var i = 0; i < 40; i++)
            {
                picture = lab.Draw(view, 2);
                Thread.Sleep(3);
            }

            LookPictures.Save(lab, picture, Path.Combine(folder, $"{name}.png"));
        }
    }

    /// <summary>A slow turn around the middle of the level: what crawls or flickers shows only there.</summary>
    /// <param name="folder">Where the pictures go: 0000.png, 0001.png and so on.</param>
    /// <param name="look">The name of a look.</param>
    /// <param name="frames">How many. Each turns by a twentieth of a degree.</param>
    /// <param name="lab">Draws.</param>
    /// <param name="folder">For a picture of each frame.</param>
    /// <param name="look">How.</param>
    /// <param name="frames">How many.</param>
    /// <param name="level">Another level than the one with the edges, for <see cref="LookPictures.Open" />.</param>
    /// <param name="from">Where the camera begins, for <see cref="LookPictures.CameraFrom" />. It turns about what it looks at.</param>
    /// <param name="isRefined">Whether every frame is refined first. What still wavers then is not noise.</param>
    public static void Turn(Lab lab, string folder, string look, int frames, string? level = null, string? from = null, bool isRefined = false)
    {
        Directory.CreateDirectory(folder);
        if (level == null)
        {
            Open(lab);
        }
        else
        {
            LookPictures.Open(lab, level, 0);
        }

        var begin = from == null ? new LevelCamera(new Vector3(MathF.Sin(25 * MathF.PI / 180) * 17, 6, MathF.Cos(25 * MathF.PI / 180) * 17), new Vector3(0, 1, -1), 42) : LookPictures.CameraFrom(from);
        var beside = begin.Position - begin.Target;
        lab.Look = look;
        for (var i = -60; i < frames; i++)
        {
            var (sin, cos) = MathF.SinCos(Math.Max(i, 0) * 0.05f * MathF.PI / 180);
            var view = new MapView(LevelView.Perspective, begin with { Position = begin.Target + new Vector3(beside.X * cos + beside.Z * sin, beside.Y, beside.Z * cos - beside.X * sin) }, Size);
            var picture = lab.Draw(view, 1);
            while (isRefined && lab.Renderer.IsRefining(view.Id))
            {
                picture = lab.Draw(view, 1);
            }

            if (i >= 0)
            {
                LookPictures.Save(lab, picture, Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{i:0000}.png")));
            }
        }
    }

    private static void Open(Lab lab)
    {
        LookPictures.Open(lab, Path.Combine(AppContext.BaseDirectory, "levels", "edges.json"), 0);
    }
}
