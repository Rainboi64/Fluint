//
// SlicesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Threading;
using Fluint.Windowing.Browser;
using Xunit;

namespace Fluint.Browser.Tests;

/// <summary>Work beside the picture where there is only one thread. Every step here takes a millisecond of a clock that the test has.</summary>
public class SlicesTests
{
    private readonly Clock _clock = new();
    private readonly Slices _slices;
    private readonly List<string> _done = [];

    public SlicesTests()
    {
        _slices = new Slices(_clock);
    }

    private IBackgroundWork Begin(string name, int steps, BackgroundKind kind = BackgroundKind.Usual)
    {
        return _slices.Start(name, () =>
        {
            _clock.Now += TimeSpan.FromMilliseconds(1);
            _done.Add(name);
            return --steps > 0;
        }, kind);
    }

    private static TimeSpan Milliseconds(double count)
    {
        return TimeSpan.FromMilliseconds(count);
    }

    [Fact]
    public void NothingHappensUntilTheSlice_AndThatEndsInTime()
    {
        var work = Begin("a", 10);
        Assert.Empty(_done);
        _slices.Run(Milliseconds(4));
        Assert.Equal(4, _done.Count);
        Assert.False(work.HasEnded);
        _slices.Run(Milliseconds(40));
        Assert.Equal(10, _done.Count);
        Assert.True(work.HasEnded);
        Assert.Equal(0, _slices.Count);
    }

    [Fact]
    public void SeveralTakeTurns_AcrossSlicesToo()
    {
        Begin("a", 3);
        Begin("b", 3);
        Begin("c", 1);
        _slices.Run(Milliseconds(2));
        _slices.Run(Milliseconds(9));
        Assert.Equal("abcabab", string.Concat(_done));
    }

    [Fact]
    public void OnASlowComputerThereIsStillOneStep()
    {
        Begin("a", 2);
        _slices.Run(TimeSpan.Zero);
        Assert.Single(_done);
    }

    [Fact]
    public void PatientWorkIsDoneTwoAtATime_InItsOrder()
    {
        foreach (var name in (string[])["a", "b", "c"])
        {
            Begin(name, 2, BackgroundKind.Patient);
        }

        _slices.Run(Milliseconds(20));
        Assert.Equal("ababcc", string.Concat(_done));
    }

    [Fact]
    public void WhoWaitsDoesItThemselves()
    {
        var (first, second) = (Begin("a", 3), Begin("b", 3));
        Assert.True(second.Wait(TimeSpan.MaxValue));
        Assert.Equal("bbb", string.Concat(_done));
        Assert.False(first.Wait(Milliseconds(2)));
        Assert.Equal("bbbaa", string.Concat(_done));
        Assert.False(first.Wait(TimeSpan.Zero));
        Assert.Equal(5, _done.Count);
    }

    [Fact]
    public void WorkInsideOfWork_KeepsToTheSameSlice()
    {
        var inner = Begin("i", 100, BackgroundKind.Deep);
        _slices.Start("outer", () => !inner.Wait(Milliseconds(50)));
        _slices.Run(Milliseconds(5));
        Assert.InRange(_done.Count, 5, 6);
        Assert.Equal(2, _slices.Count);
    }

    [Fact]
    public void WhatGoesWrongIsHeardByWhoWaits_AndByNobodyElse()
    {
        var work = _slices.Start("bad", () => throw new InvalidOperationException("It is broken."));
        Begin("a", 1);
        _slices.Run(Milliseconds(5));
        Assert.Single(_done);
        Assert.True(work.HasEnded);
        Assert.Equal("It is broken.", Assert.Throws<InvalidOperationException>(() => work.Wait(TimeSpan.Zero)).Message);
    }

    [Fact]
    public void WorkThatWaitsForItselfSaysSo()
    {
        IBackgroundWork? work = null;
        work = _slices.Start("circle", () => work!.Wait(TimeSpan.MaxValue));
        _slices.Run(Milliseconds(5));
        Assert.Contains("circle", Assert.Throws<InvalidOperationException>(() => work.Wait(TimeSpan.Zero)).Message);
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            return Now.Ticks;
        }
    }
}
