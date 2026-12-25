//
// SpeedTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>Measures a drag in a large level. The work is limited, and the times are printed.</summary>
public class SpeedTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2000)]
    [InlineData(5000)]
    public void ADragInALargeLevelIsFast(int count)
    {
        using var map = new MapDriver();
        MapDriver.Fill(map.Host.Editor, map.Session, count, i => ($"b{i}", new Vector3(i % 100 * 2 - 100, 0, i / 100 * 2 + 10)));
        map.Box("moved", new(-1, 0, -1), new(1, 2, 1));
        map.Click(LevelView.Top, new(-1, 0, 0));
        Assert.Equal(["moved"], map.Selected());

        map.Hold(map.On(LevelView.Top, new(-1, 0, 0)), map.On(LevelView.Top, new(0, 0, 0)));
        var (frames, work, ofScene) = (new List<double>(), 0L, 0L);
        for (var i = 0; i < 200; i++)
        {
            map.Input.MouseLocation = map.On(LevelView.Top, new(i % 2 * 2, 0, i % 3));
            var start = Stopwatch.GetTimestamp();
            work = Math.Max(work, Measured.Bytes(() => map.Frame()));
            frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        // What the copy of the level costs by itself, without the operation.
        var scene = new List<double>();
        for (var i = 0; i < 200; i++)
        {
            map.Host.Editor.Rollback(map.Session, true);
            map.Host.Editor.Execute(map.Session, new TranslateRequest { Objects = ["@selection"], By = new(i % 5 + 1, 0, 0) });
            var start = Stopwatch.GetTimestamp();
            ofScene = Math.Max(ofScene, Measured.Bytes(() => map.Map.Scene.Update(map.Document)));
            scene.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        frames.Sort();
        scene.Sort();
        output.WriteLine($"{count} objects: one step of a drag {frames[100]:0.00} ms (95%: {frames[190]:0.00}), of which the scene {scene[100]:0.000} ms (95%: {scene[190]:0.000})");
        output.WriteLine($"{work} bytes for a step, {ofScene} for the scene");
        Assert.InRange(work, 0, 3_000_000);
        Assert.InRange(ofScene, 0, 50_000);
        Measured.Under(50, frames[100], "one step of a drag");
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Perspective)]
    public void FindingWhatToCatchInALargeLevelIsFast(LevelView view)
    {
        const int count = 20_000;
        using var map = new MapDriver();
        MapDriver.Fill(map.Host.Editor, map.Session, count, i => ($"b{i}", new Vector3(i % 200 * 2 - 200, 0, i / 200 * 2 - 100)));
        map.MoveTo(view, new(0, 0, 0));
        Assert.NotNull(map.Map.Catch(map.Map.Pointer));

        var (times, work) = (new List<double>(), 0L);
        for (var i = 0; i < 100; i++)
        {
            var point = map.Map.Pointer + new Vector2(i % 10, i / 10);
            var start = Stopwatch.GetTimestamp();
            work = Math.Max(work, Measured.Bytes(() => map.Map.Catch(point)));
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        times.Sort();
        output.WriteLine($"{count} objects, {view}: {times[50]:0.00} ms (95%: {times[95]:0.00}), {work} bytes");
        Assert.InRange(work, 0, 1_000_000);
        Measured.Under(16, times[50], "finding what to catch");
    }
}
