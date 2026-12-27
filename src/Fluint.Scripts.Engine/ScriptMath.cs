//
// ScriptMath.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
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

    public static double Mix(double a, double b, double by)
    {
        return a + (b - a) * by;
    }

    public static ScriptColor Mix(ScriptColor a, ScriptColor b, double by)
    {
        return new ScriptColor((float)Mix(a.Red, (double)b.Red, by), (float)Mix(a.Green, (double)b.Green, by), (float)Mix(a.Blue, (double)b.Blue, by));
    }

    public static Vector3 Mix(Vector3 a, Vector3 b, double by)
    {
        return new Vector3((float)Mix(a.X, (double)b.X, by), (float)Mix(a.Y, (double)b.Y, by), (float)Mix(a.Z, (double)b.Z, by));
    }

    public static double Noise(Vector3 at, double size)
    {
        var (x, y, z) = (at.X / size, at.Y / size, at.Z / size);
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

    /// <param name="image">The picture. Its first row is at the top. Without one it is white.</param>
    /// <param name="on">Where on the face, in metres.</param>
    /// <param name="width">How wide the picture is there.</param>
    /// <param name="height">And how high.</param>
    public static ScriptColor Image(ImagePixels? image, Vector3 on, double width, double height)
    {
        if (image == null)
        {
            return new ScriptColor(1, 1, 1);
        }

        var (across, up) = (on.X / width, on.Y / height);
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

    public static Vector3 Place(double east, double up, double south)
    {
        return new Vector3((float)east, (float)up, (float)south);
    }

    public static (double, double, double) Parts(Vector3 place)
    {
        return (place.X, place.Y, place.Z);
    }

    public static double Distance(Vector3 a, Vector3 b)
    {
        var (x, y, z) = ((double)a.X - b.X, (double)a.Y - b.Y, (double)a.Z - b.Z);
        return Math.Sqrt(x * x + y * y + z * z);
    }
}
