//
// LightChecks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Levels.Looks;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Speed;

/// <summary>Whether the light that goes from wall to wall is right, on a real graphics card. Each check says what it has measured and returns 1 when that is wrong.</summary>
internal static class LightChecks
{
    private static readonly Vector2 Size = new(600, 400);

    // Where every film is kept as the bytes of its pictures, one after the other, or null.
    private static string? _films;

    public static int Run(string backend, string which, string? films = null)
    {
        _films = films;
        var checks = new Dictionary<string, Func<string, bool>> { ["room"] = WhiteRoom, ["open"] = OpenRoom, ["black"] = BlackLevel, ["walls10"] = backend => DarkRooms(backend, 10), ["walls15"] = backend => DarkRooms(backend, 15), ["walls20"] = backend => DarkRooms(backend, 20), ["grows"] = LevelGrows, ["new"] = NewBlock, ["parts"] = PartsOfLevel, ["moves"] = MovedBlock, ["dropped"] = DroppedParts, ["slow"] = SlowCard };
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
        return Room(backend, false);
    }

    // The same without one of its walls: what goes out there is gone.
    private static bool OpenRoom(string backend)
    {
        return Room(backend, true);
    }

    private static bool Room(string backend, bool isOpen)
    {
        var isRight = true;
        foreach (var (color, part) in new[] { ("#808080", 0.2159f), ("#bcbcbc", 0.5029f), ("#e7e7e7", 0.7991f) })
        {
            using var lab = new Lab(backend);
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            // Where a wall is missing the others go on to where it would end.
            var (low, high) = (new Vector3(0, 0, 0), new Vector3(4, 3, isOpen ? 5.2f : 5));
            var lamp = new Vector3(1.5f, 2, 2);
            lab.Do($$"""
                [{"op": "create_room", "name": "room", "min": [-0.2,-0.2,-0.2], "max": [4.2,3.2,5.2], "material": "wall"{{(isOpen ? ", \"open\": [\"south\"]" : "")}}},
                 {"op": "set_material_color", "material": "wall", "color": "{{color}}"},
                 {"op": "create_entity", "name": "lamp", "class": "light", "position": [{{lamp.X}},{{lamp.Y}},{{lamp.Z}}], "properties": {"intensity": 5, "color": [1,1,1]} },
                 {"op": "create_entity", "name": "sun", "class": "sun", "position": [0,9,0], "properties": {"intensity": 0} }]
                """);
            Settle(lab, new LevelCamera(new Vector3(0.5f, 1.5f, 0.5f), new Vector3(3, 1, 4), 60) { View = LevelView.Perspective });
            var places = Places(lab).Where(place => IsInside(place.At)).ToList();
            var walls = new Radiosity(low, high, 0.2f, (at, normal) => Straight(lab, at, normal), part, isOpen);
            var (worst, all, right) = (0f, 0f, 0f);
            foreach (var place in places.Where(place => IsFarFromCorners(place.At)))
            {
                var wanted = walls.Around(place.At, place.Normal);
                (all, right) = (all + place.Light.X, right + wanted);
                worst = MathF.Max(worst, MathF.Abs(place.Light.X - wanted) / wanted);
            }

            var byHand = part / (1 - part) * walls.MeanStraight;
            Console.WriteLine($"  walls that give back {part:0.00}: {all / right:0.000} of what is right, the worst place is wrong by {worst * 100:0.0} %, {places.Count} places. "
                              + $"The calculation itself: {walls.MeanAround:0.000} on average, {(isOpen ? "less than in the closed room" : "by hand")} {byHand:0.000}");
            isRight &= MathF.Abs((all / right) - 1) < 0.03f && worst < 0.15f && (isOpen || MathF.Abs((walls.MeanAround / byHand) - 1) < 0.02f) && places.Count > 100;

            bool IsInside(Vector3 at)
            {
                return at.X > low.X - 0.01f && at.Y > low.Y - 0.01f && at.Z > low.Z - 0.01f && at.X < high.X + 0.01f && at.Y < high.Y + 0.01f && at.Z < high.Z + (isOpen ? -0.01f : 0.01f);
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

    // Black gives nothing back, so nothing may be added to what lamps do.
    private static bool BlackLevel(string backend)
    {
        using var lab = new Lab(backend);
        lab.Do(LitRoom.Replace("#d8d0c4", "#000000"));
        Settle(lab, InRoom);
        var places = Places(lab);
        var most = places.Max(place => place.Light.Length());
        Console.WriteLine($"  {places.Count} places, the brightest has {most:0.000000}");
        return places.Count > 100 && most < 1e-6f;
    }

    // Eight rooms in a row, every second one with a lamp, see levels/light-walls. The others have to look exactly as without any lamp in the level, with a roof and without.
    private static bool DarkRooms(string backend, int thick)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "levels", "light-walls");
        var isRight = true;
        foreach (var (degrees, isClosed) in new[] { (0, false), (0, true), (30, false), (30, true) })
        {
            var views = File.ReadAllLines(Path.Combine(folder, $"views-{degrees}.txt")).Where(line => line.Length > 0)
                .Select(line => LookPictures.CameraFrom(line.Split(' ')[2])).ToList();
            var (most, wrong) = (0, 0);
            for (var position = 0; position < 8; position++)
            {
                var level = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, $"open-{thick}-{degrees}-{position}.json")))!.AsArray();
                if (isClosed)
                {
                    foreach (var one in JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "roof.json"))) is JsonArray many ? many.ToList() : [])
                    {
                        level.Add(one!.DeepClone());
                    }
                }

                var lit = Pictures(level.ToJsonString(), true);
                // As it is soon after the beginning, when places are mixed with many of those around them.
                lit.AddRange(Pictures(level.ToJsonString(), true, 2));
                var dark = Pictures(new JsonArray([.. level.Where(one => (string?)one!["class"] != "light").Select(one => one!.DeepClone())]).ToJsonString(), false);
                foreach (var (a, b) in lit.Zip(dark.Concat(dark)))
                {
                    for (var i = 0; i < a.Length; i++)
                    {
                        var apart = Math.Abs(a[i] - b[i]);
                        (most, wrong) = (Math.Max(most, apart), wrong + (apart > 2 ? 1 : 0));
                    }
                }
            }

            Console.WriteLine($"  walls of {thick} cm, turned by {degrees} degrees, {(isClosed ? "with a roof" : "without a roof")}: the dark rooms at 8 positions are wrong by at most {most} of 255, {wrong} by more than 2");
            isRight &= most <= 2;

            List<byte[]> Pictures(string edits, bool hasLamps, int rounds = 0)
            {
                using var lab = new Lab(backend);
                lab.Renderer.Light.Trial = new CardTrial(Rounds: rounds);
                lab.Session.Grid = lab.Session.Grid with { Snap = false };
                lab.Do(edits);
                Settle(lab, new LevelCamera(new Vector3(0, 20, 0.02f), Vector3.Zero, 50) { View = LevelView.Perspective });
                // Or the check would say nothing.
                isRight &= Places(lab).Any(place => place.Light.Length() > 0.1f) == hasLamps;
                return views.ConvertAll(camera =>
                {
                    TextureView picture = null!;
                    for (var i = 0; i < 20; i++)
                    {
                        picture = lab.Draw(new MapView(LevelView.Perspective, camera, new Vector2(300, 200)), 1);
                        lab.Finish();
                    }

                    return lab.Read(picture);
                });
            }
        }

        return isRight;
    }

    private const string LitRoom =
        """
        [{"op": "create_room", "name": "room", "min": [-0.2,-0.2,-0.2], "max": [4.2,3.2,5.2], "material": "wall"},
         {"op": "set_material_color", "material": "wall", "color": "#d8d0c4"},
         {"op": "create_entity", "name": "lamp", "class": "light", "position": [1.5,2,2], "properties": {"intensity": 5, "color": [1,1,1]} }]
        """;

    private static readonly LevelCamera InRoom = new(new Vector3(0.4f, 1.6f, 0.4f), new Vector3(3, 1, 4), 70) { View = LevelView.Perspective };

    // So much comes into the level that all places move further apart. The room that is seen stays the same all the time.
    private static bool LevelGrows(string backend)
    {
        using var lab = new Lab(backend);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        lab.Do(LitRoom);
        Settle(lab, InRoom);
        var spacing = lab.Renderer.Light.FromWalls.Solids!.Spacing;
        var pictures = Follow(lab, InRoom, 3, i =>
        {
            if (i == 5)
            {
                lab.Do("""{"op": "create_box", "name": "far", "min": [100,0,100], "max": [400,1,400], "material": "wall"}""");
            }
        });
        var then = lab.Renderer.Light.FromWalls.Solids!.Spacing;
        var (step, away) = Steps(pictures);
        Console.WriteLine($"  places were {spacing} m apart and are {then} m. From one picture to the next at most {step} of 255 on average over 8 x 8 pixels, and never more than {away} away from how it was");
        return then > spacing && step <= 16 && away <= 16;
    }

    // A block comes into a room, and then becomes longer. It begins with the light of what is around it, so it is never dark, and nothing else changes much.
    private static bool NewBlock(string backend)
    {
        using var lab = new Lab(backend);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        lab.Do(LitRoom);
        Settle(lab, InRoom);
        var pictures = Follow(lab, InRoom, 3, i =>
        {
            if (i == 5)
            {
                lab.Do("""{"op": "create_box", "name": "new", "min": [2,0,3], "max": [3,1,4], "material": "wall"}""");
            }
        });
        var (step, away) = Steps(pictures.Skip(6).ToList());
        var longer = Follow(lab, InRoom, 3, i =>
        {
            if (i is > 5 and < 45)
            {
                lab.Do("""{"op": "scale", "objects": ["new"], "factor": [1, 1.01, 1], "pivot": [2,0,3]}""");
            }
        });
        var (grown, _) = Steps(longer);
        Console.WriteLine($"  after it has come, from one picture to the next at most {step} of 255 on average over 8 x 8 pixels, and {away} from the first to any other. While it grows at most {grown} from one to the next");
        return step <= 3 && away <= 20;
    }

    // The same room whole, with the group open that it is, with another object hidden, and with its ceiling cut away. No light may be lost for that.
    private static bool PartsOfLevel(string backend)
    {
        using var lab = new Lab(backend);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        lab.Do(LitRoom.Replace("\n]", "").TrimEnd().TrimEnd(']') + """, {"op": "create_box", "name": "other", "min": [2,0,3], "max": [3,1,4], "material": "wall"}]""");
        var pictures = new List<byte[]> { lab.Read(Settle(lab, InRoom)) };
        pictures.Add(Shown(lab.Id("room"), null));
        pictures.Add(Shown(default, new ViewSection(Vector3.UnitY, 2.9f)));
        lab.Document.Registry.Set(lab.Document.FindByName("other").Single(), new HiddenMarker());
        Settle(lab, InRoom);
        pictures.Add(Shown(default, null));
        Keep(pictures);
        var light = pictures.ConvertAll(picture => Small(picture).Average());
        Console.WriteLine($"  on average {light[0]:0} of 255 whole, {light[1]:0} with the group open, {light[2]:0} without a ceiling, {light[3]:0} with a block hidden");
        return light[1] > light[0] - 4 && light[2] > light[0] - 30 && light[3] > light[0] - 4; // The ceiling itself is not in the third.

        byte[] Shown(StableId inside, ViewSection? cut)
        {
            var view = new MapView(LevelView.Perspective, InRoom, Size, section: cut);
            TextureView picture = null!;
            for (var i = 0; i < 40; i++)
            {
                lab.Scene.Update(lab.Document);
                lab.Renderer.Update(lab.Scene, new Palette(new ThemeValues()), [], [], default, null, inside);
                picture = lab.Renderer.Draw(view, Vector2.One, 1, ViewLooks.Materials);
                lab.Finish();
            }

            return lab.Read(picture);
        }
    }

    // Somebody pulls a red block past a lamp and through the sun that comes in at an open side. Its light may follow a moment later, but nothing flickers, and it is still when the block is.
    private static bool MovedBlock(string backend)
    {
        using var lab = new Lab(backend);
        lab.Session.Grid = lab.Session.Grid with { Snap = false };
        lab.Do("""
            [{"op": "create_room", "name": "room", "min": [-0.2,-0.2,-0.2], "max": [6.2,3.2,5.2], "material": "wall", "open": ["south"]},
             {"op": "set_material_color", "material": "wall", "color": "#d8d0c4"},
             {"op": "create_box", "name": "moved", "min": [0.6,0,2], "max": [1.4,1.4,2.8], "material": "red"},
             {"op": "set_material_color", "material": "red", "color": "#c03020"},
             {"op": "create_entity", "name": "lamp", "class": "light", "position": [2.6,1.2,1], "properties": {"intensity": 3, "color": [1,0.8,0.6]} },
             {"op": "create_entity", "name": "sun", "class": "sun", "position": [0,9,0], "rotation": [-40,20,0], "properties": {"intensity": 3} }]
            """);
        var camera = new LevelCamera(new Vector3(3, 2.2f, 8.4f), new Vector3(3, 1.1f, 0), 50) { View = LevelView.Perspective };
        Settle(lab, camera);
        const int moving = 120;
        var pictures = Follow(lab, camera, 5, i =>
        {
            if (i is >= 10 and < 10 + moving)
            {
                lab.Do("""{"op": "translate", "objects": ["moved"], "by": [0.032,0,0]}""");
            }
        });
        var turns = Turns(pictures.Skip(10).Take(moving).ToList());
        var (step, away) = Steps(pictures.Skip(10 + moving + 1).ToList());
        Console.WriteLine($"  {pictures.Count} pictures. While it moves {turns * 100:0.00} % of all small squares become brighter, darker and brighter again within three pictures, by more than 2 of 255. "
                          + $"When it stands still at most {step} from one picture to the next, and {away} until the light is whole");
        return pictures.Count > 200 && turns < 0.002f && step <= 4;
    }

    // Every seventh turn the card does nothing of what it was told. In the end all light is there, and it is the same.
    private static bool DroppedParts(string backend)
    {
        var (whole, _) = Light(0);
        var (some, lost) = Light(7);
        var apart = whole.Zip(some, (a, b) => (a.Light - b.Light).Length() / MathF.Max(a.Light.Length(), 0.01f)).ToList();
        Console.WriteLine($"  {lost} parts were dropped and done again. {whole.Count} places know their light, and {some.Count} with them, which is different by {apart.Average() * 100:0.0} %, at most {apart.Max() * 100:0.0} %");
        return lost > 2 && whole.Count == some.Count && apart.Max() < 0.05f;

        (List<Place>, int) Light(int every)
        {
            using var lab = new Lab(backend);
            lab.Session.Grid = lab.Session.Grid with { Snap = false };
            lab.Renderer.Light.Trial = new CardTrial(every, 1);
            lab.Do(LitRoom);
            Settle(lab, InRoom);
            return (Places(lab), lab.Renderer.Light.FromWalls.Faces!.Lost);
        }
    }

    // Rays that cost ten times as much. No picture may take much longer for that than the light may take, and while somebody does something none at all.
    private static bool SlowCard(string backend)
    {
        var isRight = true;
        foreach (var slower in new[] { 1, 10 })
        {
            using var lab = new Lab(backend, "samples/start/sponza");
            LookPictures.Open(lab, "levels/sponza.level", 0);
            lab.Renderer.Light.Trial = new CardTrial(0, slower);
            lab.Look = "materials";
            var view = new MapView(LevelView.Perspective, new LevelCamera(new Vector3(8, 2, 0), new Vector3(0, 3, 0), 60), Size);
            for (var i = 0; i < 60; i++)
            {
                lab.Draw(view, 1);
                lab.Finish();
            }

            var alone = Times(false);
            var used = Times(true);
            Console.WriteLine($"  rays that cost {slower} times as much: a picture takes {alone.Middle:0.0} ms, at most {alone.Most:0.0}. While somebody does something {used.Middle:0.0}, at most {used.Most:0.0}. "
                              + $"{lab.Renderer.Light.FromWalls.Faces!.Lost} parts dropped");
            isRight &= lab.Renderer.Light.IsWorking && alone.Most < 40 && used.Most < 25;

            (double Middle, double Most) Times(bool isUsed)
            {
                var times = new List<double>();
                for (var i = 0; i < 150; i++)
                {
                    if (isUsed)
                    {
                        lab.Renderer.Attend();
                    }

                    var before = lab.GpuMilliseconds;
                    lab.Draw(view, 1);
                    lab.Finish();
                    times.Add(lab.GpuMilliseconds - before);
                }

                // One of a hundred can be slow because of something else on the computer.
                times.Sort();
                return (times[times.Count / 2], times[^3]);
            }
        }

        return isRight;
    }

    /// <summary>Draws a view again and again, as often as a window would, and keeps every picture.</summary>
    private static List<byte[]> Follow(Lab lab, LevelCamera camera, float seconds, Action<int> before)
    {
        var view = new MapView(LevelView.Perspective, camera, Size);
        var pictures = new List<byte[]>();
        var clock = Stopwatch.StartNew();
        for (var i = 0; clock.Elapsed.TotalSeconds < seconds; i++)
        {
            before(i);
            pictures.Add(lab.Read(lab.Draw(view, 1)));
            var ahead = TimeSpan.FromSeconds((i + 1) / 60.0) - clock.Elapsed;
            if (ahead > TimeSpan.Zero)
            {
                Thread.Sleep(ahead);
            }
        }

        Keep(pictures);
        return pictures;
    }

    private static void Keep(List<byte[]> pictures)
    {
        if (_films != null)
        {
            Directory.CreateDirectory(_films);
            using var film = File.Create(Path.Combine(_films, $"{Directory.GetFiles(_films).Length:00}-{Size.X}x{Size.Y}.rgba"));
            pictures.ForEach(picture => film.Write(picture));
        }
    }

    // The largest change of an average over 8 x 8 pixels, from one picture to the next and away from the first.
    private static (int Step, int Away) Steps(List<byte[]> pictures)
    {
        var small = pictures.ConvertAll(Small);
        var step = Enumerable.Range(1, small.Count - 1).Max(i => Apart(small[i - 1], small[i]));
        return ((int)MathF.Round(step), (int)MathF.Round(small.Max(one => Apart(small[0], one))));

        static float Apart(float[] a, float[] b)
        {
            return a.Zip(b, (x, y) => MathF.Abs(x - y)).Max();
        }
    }

    // Which part of all averages goes up and down again, or down and up, from one picture to the next two.
    private static float Turns(List<byte[]> pictures)
    {
        var small = pictures.ConvertAll(Small);
        var (found, all) = (0, 0);
        for (var i = 2; i < small.Count; i++)
        {
            for (var at = 0; at < small[i].Length; at++)
            {
                var (first, then) = (small[i - 1][at] - small[i - 2][at], small[i][at] - small[i - 1][at]);
                found += first * then < 0 && MathF.Min(MathF.Abs(first), MathF.Abs(then)) > 2 ? 1 : 0;
                all++;
            }
        }

        return (float)found / all;
    }

    private static float[] Small(byte[] picture)
    {
        var (wide, high) = ((int)Size.X / 8, (int)Size.Y / 8);
        var all = new float[wide * high * 3];
        for (var i = 0; i < wide * high * 64; i++)
        {
            var (x, y) = (i % (wide * 8), i / (wide * 8));
            for (var channel = 0; channel < 3; channel++)
            {
                all[(((y / 8 * wide) + (x / 8)) * 3) + channel] += picture[(((y * (int)Size.X) + x) * 4) + channel] / 64f;
            }
        }

        return all;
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

        public Radiosity(Vector3 low, Vector3 high, float side, Func<Vector3, Vector3, float> straight, float part, bool isOpen)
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
            // Through the open side goes what falls on it.
            var parts = _squares.ConvertAll(square => isOpen && square.Normal.Z < -0.5f ? 0 : part);
            _given = [.. from.Zip(parts, (light, some) => light * some)];
            var around = new float[from.Length];
            for (var bounce = 0; bounce < 60; bounce++)
            {
                Parallel.For(0, from.Length, i => around[i] = Around(_squares[i].At, _squares[i].Normal));
                for (var i = 0; i < from.Length; i++)
                {
                    _given[i] = (from[i] + around[i]) * parts[i];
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
