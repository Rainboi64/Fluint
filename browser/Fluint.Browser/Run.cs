//
// Run.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Browser;

/// <summary>
///     Lets a level run without pictures, and tells how long the steps took and where everything is afterwards, to the last bit. The same code runs in the page and in
///     <c>Fluint.Browser.Desktop</c>, so that the two can be compared.
/// </summary>
internal static class Run
{
    public static string Measure(LevelDocument level, ILevelRunner runner, double seconds)
    {
        var steps = (int)Math.Round(seconds / LevelMotion.TimeStep);
        var times = new double[steps];
        var began = Stopwatch.GetTimestamp();
        runner.Begin(level);
        var start = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        for (var i = 0; i < steps; i++)
        {
            began = Stopwatch.GetTimestamp();
            runner.RunTo(level, (i + 1) * LevelMotion.TimeStep);
            times[i] = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }

        var text = new StringBuilder();
        var motion = level.Motion;
        // The first steps also load and compile what they need.
        var usual = times.Skip(steps / 5).Order().ToArray();
        text.AppendLine(CultureInfo.InvariantCulture, $"parts {motion.Parts.Count} loose {motion.Parts.Count(part => part.IsLoose)} things {motion.Things.Count} steps {motion.Step}");
        text.AppendLine(CultureInfo.InvariantCulture, $"start {start:0.0} ms, step {usual.Average():0.000} ms, middle {usual[usual.Length / 2]:0.000}, worst {usual[^1]:0.000}, the first {times[0]:0.0}");
        return text + Places(level);
    }

    /// <summary>Where everything that moves is now, one line for each.</summary>
    public static string Places(LevelDocument level)
    {
        var text = new StringBuilder();
        var motion = level.Motion;
        foreach (var part in motion.Parts)
        {
            Place(text, $"part {level.NameOf(part.Objects[0])}{(part.Copy is { } copy ? $" {copy}" : "")}", part.Motion);
        }

        foreach (var thing in motion.Things)
        {
            Place(text, $"thing {thing.Number}", motion.WayOf(MotionId.Of(thing.Number)) ?? RigidMotion.None);
        }

        foreach (var (name, value) in motion.Values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"value {name} {value}");
        }

        foreach (var (name, field) in motion.Fields.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            // Also a number for people: the bits may differ where nobody would see it.
            var sum = field.Cells.Cast<object>().Sum(cell => Convert.ToDouble(cell, CultureInfo.InvariantCulture));
            text.AppendLine(CultureInfo.InvariantCulture, $"cells {name} | {sum:R} {Fingerprint(MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(field.Cells), Buffer.ByteLength(field.Cells))):x}");
        }

        return text.ToString();
    }

    // Written like this, a number has all of its bits.
    private static void Place(StringBuilder text, string name, RigidMotion motion)
    {
        text.AppendLine(CultureInfo.InvariantCulture,
            $"{name} | {motion.Shift.X:R} {motion.Shift.Y:R} {motion.Shift.Z:R} {motion.X:R} {motion.Y:R} {motion.Z:R} {motion.W:R}");
    }

    private static ulong Fingerprint(ReadOnlySpan<byte> bytes)
    {
        var hash = 14695981039346656037;
        foreach (var part in bytes)
        {
            hash = (hash ^ part) * 1099511628211;
        }

        return hash;
    }
}
