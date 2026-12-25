//
// BackgroundTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Threading;
using Fluint.Tasks.Base;
using Xunit;

namespace Fluint.Implementation.Threading.Tests;

public class BackgroundTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(BackgroundKind.Usual)]
    [InlineData(BackgroundKind.Deep)]
    [InlineData(BackgroundKind.Patient)]
    public void ItGoesOnUntilThereIsNoMoreToDo(BackgroundKind kind)
    {
        var steps = 0;
        var here = Environment.CurrentManagedThreadId;
        var there = here;
        var work = new Background().Start("test", () =>
        {
            there = Environment.CurrentManagedThreadId;
            return ++steps < 5;
        }, kind);
        Assert.True(work.Wait(Patience));
        Assert.True(work.HasEnded);
        Assert.Equal(5, steps);
        Assert.NotEqual(here, there);
    }

    [Fact]
    public void WhoWaitsHearsWhatWentWrong()
    {
        var work = new Background().Start("test", () => throw new InvalidOperationException("It is broken."));
        Assert.Equal("It is broken.", Assert.Throws<InvalidOperationException>(() => work.Wait(Patience)).Message);
        Assert.True(work.HasEnded);
    }

    [Fact]
    public void PatienceEnds()
    {
        using var gate = new ManualResetEventSlim();
        var work = new Background().Start("test", () =>
        {
            gate.Wait();
            return false;
        }, BackgroundKind.Deep);
        Assert.False(work.Wait(TimeSpan.FromMilliseconds(10)));
        Assert.False(work.Wait(TimeSpan.FromMilliseconds(-10)));
        gate.Set();
        Assert.True(work.Wait(TimeSpan.MaxValue));
    }

    [Fact]
    public void TwoPatientOnesAreDoneAtATimeInTheirOrder()
    {
        var background = new Background();
        using var gate = new ManualResetEventSlim();
        var begun = new List<int>();
        var works = Enumerable.Range(0, 6).Select(number => background.Start("test", () =>
        {
            lock (begun)
            {
                begun.Add(number);
            }

            gate.Wait();
            return false;
        }, BackgroundKind.Patient)).ToList();
        Assert.True(SpinWait.SpinUntil(() =>
        {
            lock (begun)
            {
                return begun.Count == 2;
            }
        }, Patience));
        Assert.False(works[2].Wait(TimeSpan.FromMilliseconds(50)));
        lock (begun)
        {
            Assert.Equal([0, 1], begun.Order());
        }

        gate.Set();
        Assert.All(works, work => Assert.True(work.Wait(Patience)));
        Assert.Equal(Enumerable.Range(0, 6), begun.Order());
    }

    [Fact]
    public void ItCanCallItselfDeeply()
    {
        // The stack of a usual thread is over long before.
        Assert.True(new Background().Start("test", () => Down(60_000) < 0, BackgroundKind.Deep).Wait(Patience));

        static int Down(int left)
        {
            Span<long> room = stackalloc long[16];
            room[left % 16] = left;
            return left == 0 ? 0 : Down(left - 1) + (int)(room[left % 16] - left);
        }
    }
}
