//
// HandFilm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>A film of a hand: it takes the crank of the sample engine and flings it both ways, and then throws a loose crate at a tower.</summary>
internal static class HandFilm
{
    private const int Rate = 30, Seconds = 10;

    private static readonly Vector2 Size = new(1280, 720);

    // Where the crank's pin is and what it goes around.
    private static readonly Vector3 Axis = new(5.6f, 1.75f, 1.63f), Pin = new(6, 1.75f, 1.63f), Crate = new(12.6f, 0.3f, 1);

    public static void Take(Lab lab, string folder)
    {
        Directory.CreateDirectory(folder);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        lab.Look = "materials";
        lab.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "machines", "engine.json")));
        lab.Do("""[{"op": "create_box", "name": "floor", "material": "light gray", "min": [-10, -0.2, -8], "max": [40, 0, 10]}, {"op": "create_box", "name": "crate", "material": "orange", "min": [12.3, 0, 0.7], "max": [12.9, 0.6, 1.3]}, {"op": "set_loose", "objects": ["crate"]}]""");
        for (var i = 0; i < 12; i++)
        {
            var (x, y) = (16 + i % 2 * 0.52f, i / 2 * 0.5f);
            lab.Do(string.Create(CultureInfo.InvariantCulture, $$"""[{"op": "create_box", "name": "stone-{{i}}", "material": "blue", "min": [{{x}}, {{y}}, 0.6], "max": [{{x + 0.5f}}, {{y + 0.5f}}, 1.4]}, {"op": "set_loose", "objects": ["stone-{{i}}"]}]"""));
        }

        var (runner, hand) = (lab.Get<ILevelRunner>(), lab.Get<ILevelHand>());
        var motion = lab.Document.Motion;
        MotionId MoverOf(string name) => motion.MoverOf(lab.Document.FindByName(name).Single())!.Value;
        runner.RunTo(lab.Document, 0);
        var angle = 0f;
        for (var i = 0; i <= Seconds * Rate; i++)
        {
            var time = i / (float)Rate;
            var view = ViewAt(time);
            if (i > 0)
            {
                Move(time);
                runner.Update(lab.Document);
                runner.RunTo(lab.Document, time);
                if (motion.Message is { } message)
                {
                    throw new InvalidOperationException(message);
                }
            }

            LookPictures.Save(lab, lab.Draw(view, 1), Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{i:0000}.png")), pixels => Mark(pixels, view, motion));
        }

        return;

        void Move(float time)
        {
            Turn(time, 2, 9);
            Turn(time, 5, -12);
            if (time is > 8 and < 8.9f)
            {
                // Up and back, and then quickly forward.
                var part = (time - 8) / 0.9f;
                var at = part < 0.6f ? Crate + new Vector3(-0.8f, 1.5f, 0) * (part / 0.6f) : Crate + new Vector3(-0.8f, 1.5f, 0) + new Vector3(9, 1.5f, 0) * ((part - 0.6f) * 0.9f);
                hand.Hold(lab.Document, MoverOf("crate"), Crate, at);
            }
            else if (time >= 8.9f && motion.Hand != null)
            {
                hand.LetGo(lab.Document, new Vector3(9, 1.5f, 0));
            }
        }

        // Takes the pin where it is, goes round with it for a moment, and lets go.
        void Turn(float time, float from, float fast)
        {
            const float Long = 0.4f;
            if (time < from || time >= from + Long + 1.5f / Rate)
            {
                return;
            }

            var pin = motion.PartOf(lab.Document.FindByName("crank-pin").Single())!.Motion.Moved((Double3)Pin).ToVector3();
            if (motion.Hand == null && time < from + 0.1f)
            {
                angle = MathF.Atan2(pin.Y - Axis.Y, pin.X - Axis.X);
            }
            else if (time < from + Long)
            {
                angle += fast / Rate;
            }
            else
            {
                hand.LetGo(lab.Document, new Vector3(-MathF.Sin(angle), MathF.Cos(angle), 0) * (0.4f * fast));
                return;
            }

            hand.Hold(lab.Document, MoverOf("crank-pin"), pin, Axis + new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0) * 0.4f);
        }
    }

    // Close to the crank first, and then over to the crate.
    private static MapView ViewAt(float time)
    {
        var part = Math.Clamp((time - 6.6f) / 1.2f, 0, 1);
        part = part * part * (3 - 2 * part);
        var (from, at) = (Vector3.Lerp(new Vector3(6.6f, 3.2f, 6.6f), new Vector3(13.8f, 3.4f, 9.5f), part), Vector3.Lerp(new Vector3(6.2f, 1.7f, 0.5f), new Vector3(14.4f, 1.6f, 1), part));
        return new MapView(LevelView.Perspective, new LevelCamera(from, at, 44) { View = LevelView.Perspective }, Size);
    }

    // A ring where the hand is and a line to what it holds, as in the editor.
    private static void Mark(byte[] pixels, MapView view, LevelMotion motion)
    {
        if (motion.Hand is not { } hand || motion.WayOf(hand.What) is not { } way)
        {
            return;
        }

        var (from, to) = (view.ToScreen(way.Moved(hand.AtRest).ToVector3()), view.ToScreen(hand.Target.ToVector3()));
        for (var y = 0; y < (int)Size.Y; y++)
        {
            for (var x = 0; x < (int)Size.X; x++)
            {
                var at = new Vector2(x, y);
                var line = to - from;
                var along = line.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(at - from, line) / line.LengthSquared(), 0, 1) : 0;
                if (Vector2.Distance(at, from + line * along) < 2 || Math.Abs(Vector2.Distance(at, to) - 13) < 2)
                {
                    var i = (y * (int)Size.X + x) * 4;
                    (pixels[i], pixels[i + 1], pixels[i + 2]) = (150, 110, 240);
                }
            }
        }
    }
}
