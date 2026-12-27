//
// LightChecks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Runtime.InteropServices;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Speed;

/// <summary>Whether the light that goes from wall to wall is right, on a real graphics card. Each check says what it has measured and returns 1 when that is wrong.</summary>
internal static class LightChecks
{
    private static readonly Vector2 Size = new(600, 400);

    public static int Run(string backend, string which)
    {
        var checks = new Dictionary<string, Func<string, bool>> { ["room"] = WhiteRoom };
        var isRight = true;
        foreach (var (name, check) in checks.Where(one => which == "all" || which.Split(',').Contains(one.Key)))
        {
            var clock = Stopwatch.StartNew();
            var isGood = check(backend);
            isRight &= isGood;
            Console.WriteLine($"{(isGood ? "ok   " : "WRONG")} {name}, {clock.Elapsed.TotalSeconds:0.0} s");
        }

        return isRight ? 0 : 1;
    }

    // Lamps in a closed room whose walls all give back the same part of the light. Then all light that ever falls on the walls is that of the lamps divided by what is lost each time, and
    // how it is spread follows from the walls alone, calculated here without a single ray.
    private static bool WhiteRoom(string backend)
    {
        var isRight = true;
        foreach (var (color, part) in new[] { ("#808080", 0.2159f), ("#bcbcbc", 0.5029f), ("#e7e7e7", 0.7991f) })
        {
            using var lab = new Lab(backend);
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            var (low, high) = (new Vector3(0, 0, 0), new Vector3(4, 3, 5));
            var lamp = new Vector3(1.5f, 2, 2);
            lab.Do($$"""
                [{"op": "create_room", "name": "room", "min": [-0.2,-0.2,-0.2], "max": [4.2,3.2,5.2], "material": "wall"},
                 {"op": "set_material_color", "material": "wall", "color": "{{color}}"},
                 {"op": "create_entity", "name": "lamp", "class": "light", "position": [{{lamp.X}},{{lamp.Y}},{{lamp.Z}}], "properties": {"intensity": 5, "color": [1,1,1]} }]
                """);
            Settle(lab, new LevelCamera(new Vector3(0.5f, 1.5f, 0.5f), new Vector3(3, 1, 4), 60) { View = LevelView.Perspective });
            var places = Places(lab).Where(place => IsInside(place.At)).ToList();
            var walls = new Radiosity(low, high, 0.2f, (at, normal) => Straight(lab, at, normal), part);
            var (worst, all, right) = (0f, 0f, 0f);
            foreach (var place in places.Where(place => IsFarFromCorners(place.At)))
            {
                var wanted = walls.Around(place.At, place.Normal);
                (all, right) = (all + place.Light.X, right + wanted);
                worst = MathF.Max(worst, MathF.Abs(place.Light.X - wanted) / wanted);
            }

            var byHand = part / (1 - part) * walls.MeanStraight;
            Console.WriteLine($"  walls that give back {part:0.00}: {all / right:0.000} of what is right, the worst place is wrong by {worst * 100:0.0} %, {places.Count} places. "
                              + $"The calculation itself: {walls.MeanAround:0.000} on average, by hand {byHand:0.000}");
            isRight &= MathF.Abs((all / right) - 1) < 0.03f && worst < 0.15f && MathF.Abs((walls.MeanAround / byHand) - 1) < 0.02f && places.Count > 100;

            bool IsInside(Vector3 at)
            {
                return at.X > low.X - 0.01f && at.Y > low.Y - 0.01f && at.Z > low.Z - 0.01f && at.X < high.X + 0.01f && at.Y < high.Y + 0.01f && at.Z < high.Z + 0.01f;
            }

            // The calculation takes small squares for points, which is wrong beside another wall.
            bool IsFarFromCorners(Vector3 at)
            {
                var (a, b) = (at - low, high - at);
                float[] away = [Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)];
                return away.Count(one => one > 0.4f) == 2;
            }
        }

        return isRight;
    }

    // What the shaders do with lamps, without shadows.
    private static float Straight(Lab lab, Vector3 at, Vector3 normal)
    {
        var all = 0f;
        foreach (var lamp in lab.Get<ILevelLights>().Of(lab.Document).Lamps)
        {
            var way = lamp.Position - at;
            var squared = MathF.Max(way.LengthSquared(), 0.01f);
            var far = squared / MathF.Pow(LevelLight.ReachOf(lamp), 2);
            all += far < 1 ? lamp.Color.X / squared * (1 - (far * far)) * (1 - (far * far)) * MathF.Max(Vector3.Dot(normal, way) / MathF.Sqrt(squared), 0) : 0;
        }

        return all;
    }

    /// <summary>Draws until all light is found.</summary>
    private static TextureView Settle(Lab lab, LevelCamera camera)
    {
        var view = new MapView(LevelView.Perspective, camera, Size);
        TextureView picture = null!;
        for (var i = 0; i < 20; i++)
        {
            picture = lab.Draw(view, 1);
            lab.Finish();
        }

        var clock = Stopwatch.StartNew();
        while (lab.Renderer.IsRefining(view.Id))
        {
            if (clock.Elapsed.TotalSeconds > 60)
            {
                throw new TimeoutException("The light is not ready after a minute.");
            }

            picture = lab.Draw(view, 1);
            lab.Finish();
        }

        return picture;
    }

    /// <summary>All places in the level that know their light, with what was found there.</summary>
    private static List<Place> Places(Lab lab)
    {
        if (lab.Renderer.Light.FromWalls is not ({ } solids, { Found: { } picture }))
        {
            throw new InvalidOperationException("There is no light on the faces.");
        }

        var numbers = solids.Numbers;
        var pixels = MemoryMarshal.Cast<byte, System.Half>(lab.ReadRaw(picture));
        var found = new List<Place>();
        foreach (var thing in solids.Things)
        {
            var (x, y, z) = (numbers[thing.At], numbers[thing.At + 1], numbers[thing.At + 2]);
            var form = (int)numbers[thing.At + 3].Z;
            for (var i = 0; i < thing.Places; i++)
            {
                var place = numbers[form + (int)numbers[form].Z + i];
                var normal = PackedNormal.Read(place.W);
                var at = (thing.FirstPlace + i) * 4;
                if ((float)pixels[at + 3] % 4 is > 0 and <= 1.4f)
                {
                    found.Add(new Place(Turned(new Vector3(place.X - x.W, place.Y - y.W, place.Z - z.W)), Turned(normal), new Vector3((float)pixels[at], (float)pixels[at + 1], (float)pixels[at + 2])));
                }
            }

            Vector3 Turned(Vector3 there)
            {
                return (new Vector3(x.X, x.Y, x.Z) * there.X) + (new Vector3(y.X, y.Y, y.Z) * there.Y) + (new Vector3(z.X, z.Y, z.Z) * there.Z);
            }
        }

        return found;
    }

    private readonly record struct Place(Vector3 At, Vector3 Normal, Vector3 Light);

    /// <summary>The light in an empty box whose walls all give back the same part of it: every small square of a wall asks every other one.</summary>
    private sealed class Radiosity
    {
        private readonly List<(Vector3 At, Vector3 Normal)> _squares = [];
        private readonly float[] _given;

        public Radiosity(Vector3 low, Vector3 high, float side, Func<Vector3, Vector3, float> straight, float part)
        {
            var size = high - low;
            for (var axis = 0; axis < 3; axis++)
            {
                var (u, v) = ((axis + 1) % 3, (axis + 2) % 3);
                var (across, along) = ((int)MathF.Round(size[u] / side), (int)MathF.Round(size[v] / side));
                for (var i = 0; i < across * along * 2; i++)
                {
                    var (at, normal) = (low, default(Vector3));
                    at[u] += ((i / 2 % across) + 0.5f) * size[u] / across;
                    at[v] += ((i / 2 / across) + 0.5f) * size[v] / along;
                    at[axis] = i % 2 == 0 ? low[axis] : high[axis];
                    normal[axis] = i % 2 == 0 ? 1 : -1;
                    _squares.Add((at, normal));
                }
            }

            var from = _squares.Select(square => straight(square.At, square.Normal)).ToArray();
            _given = Array.ConvertAll(from, light => light * part);
            var around = new float[from.Length];
            for (var bounce = 0; bounce < 60; bounce++)
            {
                Parallel.For(0, from.Length, i => around[i] = Around(_squares[i].At, _squares[i].Normal));
                for (var i = 0; i < from.Length; i++)
                {
                    _given[i] = (from[i] + around[i]) * part;
                }
            }

            (MeanStraight, MeanAround) = (from.Average(), around.Average());
        }

        /// <summary>All squares are nearly the same size, so their average is that of the walls.</summary>
        public float MeanStraight
        {
            get;
        }

        public float MeanAround
        {
            get;
        }

        /// <summary>The light that comes to a place from the walls. All that it sees together is a whole, which makes up for squares that are too near to be points.</summary>
        public float Around(Vector3 at, Vector3 normal)
        {
            var (all, seen) = (0f, 0f);
            for (var i = 0; i < _squares.Count; i++)
            {
                var way = _squares[i].At - at;
                var squared = way.LengthSquared();
                var slants = Vector3.Dot(way, normal) * -Vector3.Dot(way, _squares[i].Normal);
                if (slants > 1e-6f && squared > 1e-6f)
                {
                    var share = slants / (squared * squared);
                    (all, seen) = (all + (share * _given[i]), seen + share);
                }
            }

            return all / seen;
        }
    }
}
