//
// ScriptMath.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>What the operations of the language do in .NET, where one instruction is not enough. <see cref="ScriptOperations" /> says what they mean.</summary>
internal static class ScriptMath
{
    public static double Divide(double a, double b)
    {
        return b == 0 ? 0 : a / b;
    }

    public static double Remainder(double a, double b)
    {
        if (b == 0)
        {
            return 0;
        }

        var rest = a % b;
        return rest != 0 && rest < 0 != b < 0 ? rest + b : rest;
    }

    public static double Power(double a, double b)
    {
        var power = Math.Pow(a, b);
        return double.IsNaN(power) ? 0 : power;
    }

    /// <summary>Between two others. When they are the wrong way round, the upper one counts.</summary>
    public static double Within(double value, double least, double most)
    {
        return value > least ? value < most ? value : most : least < most ? least : most;
    }

    public static int Within(int value, int least, int most)
    {
        return value > least ? value < most ? value : most : least < most ? least : most;
    }

    public static double Round(double a)
    {
        return Math.Round(a, MidpointRounding.AwayFromZero);
    }

    public static double SquareRoot(double a)
    {
        return a > 0 ? Math.Sqrt(a) : 0;
    }

    public static double Sine(double degrees)
    {
        return Math.Sin(degrees * (Math.PI / 180));
    }

    public static double Cosine(double degrees)
    {
        return Math.Cos(degrees * (Math.PI / 180));
    }

    public static int ToWhole(double value)
    {
        // The cast ends at the largest and the smallest one and makes 0 of what is no number.
        return (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    public static float ToCell(double value)
    {
        // Adding zero turns -0 into 0. They are equal but have other bits.
        return double.IsNaN(value) ? 0 : (float)value + 0f;
    }

    public static bool Chance(ulong key, double of)
    {
        return SeededDice.ToFraction(SeededDice.Mix(key, 0)) < of;
    }

    public static double Random(ulong key, double from, double to)
    {
        return from + (to - from) * SeededDice.ToFraction(SeededDice.Mix(key, 0));
    }

    public static double Mix(double a, double b, double by)
    {
        return a + (b - a) * by;
    }

    public static ScriptColor Mix(ScriptColor a, ScriptColor b, double by)
    {
        return new ScriptColor((float)Mix(a.Red, (double)b.Red, by), (float)Mix(a.Green, (double)b.Green, by), (float)Mix(a.Blue, (double)b.Blue, by));
    }

    public static Pose Mix(Pose a, Pose b, double by)
    {
        var at = new Vector3((float)Mix(a.Position.X, (double)b.Position.X, by), (float)Mix(a.Position.Y, (double)b.Position.Y, by), (float)Mix(a.Position.Z, (double)b.Position.Z, by));

        // The short way round.
        var (p, q) = (a.Rotation, b.Rotation);
        var side = p.X * q.X + p.Y * q.Y + p.Z * q.Z + p.W * q.W < 0 ? -1.0 : 1.0;
        return new Pose(at, p.Equals(q) ? p : Quaternion.Normalize(new Quaternion((float)Mix(p.X, q.X * side, by), (float)Mix(p.Y, q.Y * side, by), (float)Mix(p.Z, q.Z * side, by), (float)Mix(p.W, q.W * side, by))));
    }

    public static double Noise(Pose at, double size)
    {
        var (x, y, z) = (at.Position.X / size, at.Position.Y / size, at.Position.Z / size);
        var (left, low, back) = (Math.Floor(x), Math.Floor(y), Math.Floor(z));
        var (a, b, c) = (Smooth(x - left), Smooth(y - low), Smooth(z - back));
        var (i, j, k) = ((uint)(long)left, (uint)(long)low, (uint)(long)back);
        return Mix(Mix(Mix(Corner(i, j, k), Corner(i + 1, j, k), a), Mix(Corner(i, j + 1, k), Corner(i + 1, j + 1, k), a), b),
            Mix(Mix(Corner(i, j, k + 1), Corner(i + 1, j, k + 1), a), Mix(Corner(i, j + 1, k + 1), Corner(i + 1, j + 1, k + 1), a), b), c);

        static double Smooth(double t)
        {
            return t * t * (3 - 2 * t);
        }

        static double Corner(uint x, uint y, uint z)
        {
            var h = (x * 0x8DA6B343u) ^ (y * 0xD8163841u) ^ (z * 0xCB1AB31Fu);
            h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
            h = (h ^ (h >> 12)) * 0x297A2D39u;
            h ^= h >> 15;
            return h * (1.0 / 4294967296.0);
        }
    }

    /// <param name="image">The picture. Its first row is at the top.</param>
    /// <param name="across">1 is the picture once, to the right.</param>
    /// <param name="up">1 is the picture once.</param>
    public static ScriptColor Image(ImagePixels image, double across, double up)
    {
        var (x, y) = ((across - Math.Floor(across)) * image.Width - 0.5, (Math.Ceiling(up) - up) * image.Height - 0.5);
        var (left, top) = ((int)Math.Floor(x), (int)Math.Floor(y));
        return new ScriptColor(Part(0), Part(1), Part(2));

        float Part(int color)
        {
            var shown = Mix(Mix(At(left, top), At(left + 1, top), x - left), Mix(At(left, top + 1), At(left + 1, top + 1), x - left), y - top) / 255;
            return (float)(shown <= 0.04045 ? shown / 12.92 : Math.Pow((shown + 0.055) / 1.055, 2.4));

            double At(int column, int row)
            {
                return image.Data[((row + image.Height) % image.Height * image.Width + (column + image.Width) % image.Width) * 4 + color];
            }
        }
    }

    public static ScriptColor Color(double red, double green, double blue)
    {
        return new ScriptColor((float)red, (float)green, (float)blue);
    }

    public static (double, double, double) Parts(ScriptColor color)
    {
        return (color.Red, color.Green, color.Blue);
    }

    public static Pose Place(double east, double up, double south)
    {
        return Pose.At(new Vector3((float)east, (float)up, (float)south));
    }

    public static (double, double, double) Parts(Pose place)
    {
        return (place.Position.X, place.Position.Y, place.Position.Z);
    }

    public static double Distance(Pose a, Pose b)
    {
        var (x, y, z) = ((double)a.Position.X - b.Position.X, (double)a.Position.Y - b.Position.Y, (double)a.Position.Z - b.Position.Z);
        return Math.Sqrt(x * x + y * y + z * z);
    }

    public static bool Same(Pose a, Pose b)
    {
        return a.Equals(b);
    }

    public static bool Same(string a, string b)
    {
        return string.Equals(a, b, StringComparison.Ordinal);
    }

    // What is outside of the grid has nothing, and nothing can be put there.

    public static T ReadCell<T>(T[]? cells, int cell) where T : struct
    {
        // Before the level plays there are none.
        return cells != null && (uint)cell < (uint)cells.Length ? cells[cell] : default;
    }

    public static void WriteCell<T>(T[] cells, int cell, T value)
    {
        if ((uint)cell < (uint)cells.Length)
        {
            cells[cell] = value;
        }
    }

    /// <summary>A name one step further in, with the rounds of all loops around it.</summary>
    public static PieceName Child(PieceName name, string step, params string[] rounds)
    {
        return rounds.Length == 0 ? name.Child(step) : name.Child($"{step} {string.Join('-', rounds)}");
    }

    /// <summary>What a round of a loop is called.</summary>
    public static string Round(string called, int round)
    {
        return called.Length == 0 ? round.ToString(CultureInfo.InvariantCulture) : called;
    }
}
