//
// ScriptPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Export;

/// <summary>A material that a script calculates, as pictures that repeat, because other programs cannot run the script.</summary>
/// <param name="Color">The colour.</param>
/// <param name="Reflections">Green is how rough it is, blue how metallic. Null when both are the same everywhere.</param>
/// <param name="Normals">The bumps, or null when there are none.</param>
/// <param name="Surface">What has no picture, or is the same everywhere.</param>
internal sealed record ScriptPicture(LevelImage Color, LevelImage? Reflections, LevelImage? Normals, MaterialSurface Surface);

/// <summary>Draws them.</summary>
internal sealed class ScriptPictures(IMaterialScripts scripts)
{
    /// <summary>How much of a surface a picture shows, in metres, and its pixels.</summary>
    public const int Size = 4, Pixels = 1024;

    // Near two of the edges the picture goes over into what is on the other side of it, so that no seam is seen where it repeats.
    private const float Seam = 0.5f;

    private readonly Dictionary<string, bool> _hasWays = new(StringComparer.Ordinal);

    /// <summary>A floor, a wall and a ceiling.</summary>
    public static IReadOnlyList<(string Name, Vector3 Facing)> Ways => [("up", Vector3.UnitY), ("", Vector3.UnitZ), ("down", -Vector3.UnitY)];

    /// <summary>Which of <see cref="Ways" /> a face with this normal is. Always the wall when the script does not care.</summary>
    public int WayOf(string material, Vector3 normal)
    {
        if (!_hasWays.TryGetValue(material, out var hasWays))
        {
            _hasWays.Add(material, hasWays = HasWays(material));
        }

        return !hasWays ? 1 : normal.Y > 0.7f ? 0 : normal.Y < -0.7f ? 2 : 1;
    }

    /// <returns>Null when the script does not work.</returns>
    public ScriptPicture? Draw(string material, int way)
    {
        if (scripts.Load(material) is not { } script)
        {
            return null;
        }

        var looks = new ScriptLook[Pixels * Pixels];
        Parallel.For(0, Pixels, row => Fill(material, Ways[way].Facing, row, looks.AsSpan(row * Pixels, Pixels)));
        var average = script.Average with
        {
            Roughness = (float)looks.Average(look => look.Roughness), Metalness = (float)looks.Average(look => look.Metalness), Glow = (float)looks.Average(look => look.Glow),
            Transparency = script.Shader.IsSeeThrough ? (float)looks.Average(look => look.Transparency) : 0
        };
        var isUneven = Differs(look => look.Roughness) || Differs(look => look.Metalness);
        return new ScriptPicture(Picture(at =>
            {
                var (r, g, b) = looks[at].Color.ToMaterialColor();
                return (r, g, b);
            }), isUneven ? Picture(at => (255, Byte(looks[at].Roughness), Byte(looks[at].Metalness))) : null, script.Shader.HasBumps ? Picture(Normal) : null,
            average);

        bool Differs(Func<ScriptLook, double> value)
        {
            var first = value(looks[0]);
            return looks.Any(look => Math.Abs(value(look) - first) > 0.002);
        }

        // Up is up in the picture, as in the pictures of bumps that materials have.
        (byte, byte, byte) Normal(int at)
        {
            var (x, y) = (at % Pixels, at / Pixels);
            const double step = 2.0 * Size / Pixels;
            var right = (Height(x + 1, y) - Height(x - 1, y)) / step;
            var up = (Height(x, y - 1) - Height(x, y + 1)) / step;
            var length = Math.Sqrt(right * right + up * up + 1);
            return (Byte(0.5 - right / length / 2), Byte(0.5 - up / length / 2), Byte(0.5 + 1 / length / 2));
        }

        double Height(int x, int y)
        {
            return looks[(y + Pixels) % Pixels * Pixels + (x + Pixels) % Pixels].Bumps;
        }
    }

    private void Fill(string material, Vector3 facing, int row, Span<ScriptLook> looks)
    {
        const float pixel = (float)Size / Pixels;
        var y = Size - (row + 0.5f) * pixel;
        Line(y, looks);
        if (y > Size - Seam)
        {
            var other = new ScriptLook[Pixels];
            Line(y - Size, other);
            Mix(looks, other, _ => (y - Size + Seam) / Seam);
        }

        void Line(float height, Span<ScriptLook> into)
        {
            Points(0, height, into);
            var beside = new ScriptLook[Pixels];
            Points(-Size, height, beside);
            Mix(into, beside, x => ((x + 0.5f) * pixel - Size + Seam) / Seam);
        }

        void Points(float shift, float height, Span<ScriptLook> into)
        {
            var points = new ScriptPoint[Pixels];
            for (var x = 0; x < Pixels; x++)
            {
                var on = new Vector2((x + 0.5f) * pixel + shift, height);
                points[x] = new ScriptPoint(facing.Y == 0 ? new Vector3(on.X, on.Y, 0) : new Vector3(on.X, 0, facing.Y * -on.Y), on, facing);
            }

            scripts.Calculate(material, points, into);
        }

        static void Mix(Span<ScriptLook> looks, ReadOnlySpan<ScriptLook> others, Func<int, float> share)
        {
            for (var x = 0; x < looks.Length; x++)
            {
                var t = share(x);
                if (t <= 0)
                {
                    continue;
                }

                t = t * t * (3 - 2 * t);
                var (a, b) = (looks[x], others[x]);
                looks[x] = new ScriptLook(new ScriptColor(a.Color.Red + (b.Color.Red - a.Color.Red) * t, a.Color.Green + (b.Color.Green - a.Color.Green) * t, a.Color.Blue + (b.Color.Blue - a.Color.Blue) * t),
                    Between(a.Roughness, b.Roughness), Between(a.Metalness, b.Metalness), Between(a.Bumps, b.Bumps), Between(a.Glow, b.Glow), Between(a.Transparency, b.Transparency));

                double Between(double from, double to)
                {
                    return from + (to - from) * t;
                }
            }
        }
    }

    // Whether a floor looks different from a wall at the same place. The script knows, and trying it out is the shortest way to ask.
    private bool HasWays(string material)
    {
        const int count = 256;
        var all = Ways.Select(way =>
        {
            var points = Enumerable.Range(0, count).Select(i => new Vector3(i * 0.7548776f % 1, i * 0.5698402f % 1, i * 0.4301597f % 1) * Size).Select(at => new ScriptPoint(at, new Vector2(at.X, at.Y), way.Facing)).ToArray();
            var looks = new ScriptLook[count];
            return scripts.Calculate(material, points, looks) ? looks : [];
        }).ToList();
        return all.Skip(1).Any(looks => !looks.SequenceEqual(all[0]));
    }

    private static LevelImage Picture(Func<int, (byte, byte, byte)> colorAt)
    {
        var pixels = new byte[Pixels * Pixels * 4];
        Parallel.For(0, Pixels, row =>
        {
            for (var at = row * Pixels; at < (row + 1) * Pixels; at++)
            {
                (pixels[at * 4], pixels[at * 4 + 1], pixels[at * 4 + 2]) = colorAt(at);
                pixels[at * 4 + 3] = 255;
            }
        });
        return new LevelImage(Pixels, Pixels, pixels, []);
    }

    private static byte Byte(double value)
    {
        return (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
    }
}
