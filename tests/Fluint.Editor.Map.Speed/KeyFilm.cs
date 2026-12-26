//
// KeyFilm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Scripts.Tests;

namespace Fluint.Editor.Map.Speed;

/// <summary>Pictures of somebody who drives something with the keyboard. The keys go through the editor, which also takes the camera along, and are drawn into the picture.</summary>
internal static class KeyFilm
{
    private const int Cap = 34, Gap = 5, Margin = 24, Dot = 3;

    private static readonly Vector2 Size = new(960, 540);

    // Where the caps are, in caps from the left and from the bottom, how wide they are, and what is on them in dots.
    private static readonly (Key Key, float Left, int Up, float Wide, string[] Sign)[] Caps =
    [
        (Key.W, 1, 2, 1, ["#...#", "#...#", "#...#", "#.#.#", "##.##"]),
        (Key.A, 0, 1, 1, [".###.", "#...#", "#####", "#...#", "#...#"]),
        (Key.S, 1, 1, 1, [".####", "#....", ".###.", "....#", "####."]),
        (Key.D, 2, 1, 1, ["####.", "#...#", "#...#", "#...#", "####."]),
        (Key.Space, 0, 0, 3, []),
        (Key.Up, 3.5f, 2, 1, ["..#..", ".###.", "#.#.#", "..#..", "..#.."]),
        (Key.Down, 3.5f, 1, 1, ["..#..", "..#..", "#.#.#", ".###.", "..#.."])
    ];

    /// <param name="lab">Where the level is drawn.</param>
    /// <param name="folder">Where the pictures go: 0000.png, 0001.png and so on.</param>
    /// <param name="level">A file of the project, or operations as JSON.</param>
    /// <param name="driven">The name of what is taken over.</param>
    /// <param name="plan">Which key is held from which second to which, as in "Space@0-3,Up@4.5-6.3". Or "round": around the course of the sample, by looking where it is.</param>
    /// <param name="seconds">How long it runs.</param>
    /// <param name="rate">Pictures per second.</param>
    /// <param name="from">Where the camera is before, and what it looks at: six numbers. Otherwise it sees all of the level.</param>
    public static void Take(Lab lab, string folder, string level, string driven, string plan, int seconds, int rate, string? from)
    {
        Directory.CreateDirectory(folder);
        LookPictures.Open(lab, level, 0);
        lab.Workspace.Documents.Add(lab.Document);
        lab.Workspace.Current = lab.Document;
        var (runner, input) = (lab.Get<ILevelRunner>(), new ScriptedInput());
        var map = new MapController(lab.Workspace, lab.Get<ILevelEditor>(), lab.Get<ILevelDocuments>(), lab.Get<ISolidTriangulator>(), () => []);
        (map.Followed.Keys, map.Followed.Scripts) = (lab.Get<ILevelKeys>(), lab.Get<ILevelScripts>());
        map.Update(input, 0, null, true);
        var view = map.State.FindView(LevelViews.NameOf(LevelView.Perspective))!;
        map.Session.Cameras[view] = Start(lab, from);
        var body = lab.Document.FindByName(driven).Single();
        map.State.GoAlong(lab.Document, new MotionId(lab.Document.IdOf(body)), view, true);
        var isRound = plan == "round";
        var planned = isRound ? [] : plan.Split(',').Select(text =>
        {
            var parts = text.Split('@', '-');
            return (Key: Enum.Parse<Key>(parts[0]), From: double.Parse(parts[1], CultureInfo.InvariantCulture), To: double.Parse(parts[2], CultureInfo.InvariantCulture));
        }).ToList();
        IReadOnlyCollection<Key> held = [];
        for (var i = 0; i <= seconds * rate; i++)
        {
            var time = i / (double)rate;
            runner.Update(lab.Document);
            runner.RunTo(lab.Document, time);
            if (lab.Document.Motion.Message is { } message)
            {
                throw new InvalidOperationException(message);
            }

            if (!isRound)
            {
                held = [.. planned.Where(key => time >= key.From && time < key.To).Select(key => key.Key)];
            }
            else if (i % Math.Max(rate / 8, 1) == 0 && lab.Document.Motion.PartOf(body) is { } part)
            {
                held = KeyDriver.Steer(part.Middle, part.Motion.Turned(new Double3(1, 0, 0)), KeyDriver.Outside); // As often as a person looks.
            }

            input.Release([.. Caps.Select(cap => cap.Key).Except(held)]).Press([.. held]);
            map.Update(input, 1.0 / rate, null, true);
            input.NextFrame();
            if (map.State.Follow is not { IsOver: false })
            {
                throw new InvalidOperationException("The view does not go along any more.");
            }

            var seen = new MapView(LevelView.Perspective, map.Session.Cameras[view], Size);
            LookPictures.Save(lab, lab.Draw(seen, 1), Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{i:0000}.png")), pixels => Mark(pixels, lab.Document.Motion.KeysAfter(lab.Document.Motion.Step)));
        }

        Console.WriteLine($"{lab.Document.Motion.KeyMoments.Count} times other keys");
    }

    private static LevelCamera Start(Lab lab, string? from)
    {
        if (from != null)
        {
            var numbers = from.Split(',').Select(text => float.Parse(text, CultureInfo.InvariantCulture)).ToArray();
            return new LevelCamera(new Vector3(numbers[0], numbers[1], numbers[2]), new Vector3(numbers[3], numbers[4], numbers[5]), 50) { View = LevelView.Perspective };
        }

        var bounds = lab.Document.Bounds()!.Value;
        var camera = new LevelCamera(bounds.Center + new Vector3(-0.25f, 0.5f, 1) * bounds.Size.Length(), bounds.Center, 50) { View = LevelView.Perspective };
        return new MapView(LevelView.Perspective, camera, Size).Framing(bounds);
    }

    // What the level has heard, and not what was pressed.
    private static void Mark(byte[] pixels, IReadOnlyCollection<Key> held)
    {
        foreach (var (key, left, up, wide, sign) in Caps)
        {
            var isHeld = held.Contains(key);
            var (width, x, y) = ((int)(wide * Cap + (wide - 1) * Gap), Margin + (int)(left * (Cap + Gap)), (int)Size.Y - Margin - Cap - up * (Cap + Gap));
            Fill(x, y, width, Cap, isHeld ? (150, 110, 240) : (30, 30, 36), isHeld ? 1 : 0.6f);
            for (var row = 0; row < sign.Length; row++)
            {
                for (var column = 0; column < sign[row].Length; column++)
                {
                    if (sign[row][column] == '#')
                    {
                        Fill(x + (width - 5 * Dot) / 2 + column * Dot, y + (Cap - 5 * Dot) / 2 + row * Dot, Dot, Dot, (240, 240, 245), 1);
                    }
                }
            }
        }

        void Fill(int x, int y, int width, int height, (int Red, int Green, int Blue) color, float part)
        {
            for (var row = y; row < y + height; row++)
            {
                for (var column = x; column < x + width; column++)
                {
                    var i = (row * (int)Size.X + column) * 4;
                    pixels[i] = (byte)(pixels[i] + (color.Red - pixels[i]) * part);
                    pixels[i + 1] = (byte)(pixels[i + 1] + (color.Green - pixels[i + 1]) * part);
                    pixels[i + 2] = (byte)(pixels[i + 2] + (color.Blue - pixels[i + 2]) * part);
                }
            }
        }
    }
}
