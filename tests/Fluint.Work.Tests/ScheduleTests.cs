using Fluint.Layer.Work;

namespace Fluint.Work.Tests;

public class ScheduleTests
{
    private static WorkSchedule Every(TimeSpan time)
    {
        return new WorkSchedule { Id = "tick", Every = time, Request = Bench.Request("tick") };
    }

    [Fact]
    public async Task AnInterval_AddsAJobEachTime_AndStaysOnItsGrid()
    {
        using var bench = new Bench();
        bench.Handle("tick", _ => null);
        var start = bench.Clock.GetUtcNow();
        Assert.Equal(start.AddMinutes(1), bench.Queue.Schedule(Every(TimeSpan.FromMinutes(1))).NextAt);

        await bench.Round();
        Assert.Equal(0, bench.Queue.List(new WorkQuery()).Total);

        // Late by ten seconds, but the next one is on the minute all the same.
        bench.Clock.Advance(TimeSpan.FromSeconds(70));
        await bench.Round();
        Assert.Equal("tick", bench.Queue.List(new WorkQuery()).Items.Single().ScheduleId);
        Assert.Equal(start.AddMinutes(2), bench.Queue.Schedules().Single().NextAt);

        bench.Clock.Advance(TimeSpan.FromSeconds(50));
        await bench.Round();
        Assert.Equal(2, bench.Queue.List(new WorkQuery()).Total);

        Assert.True(bench.Queue.Unschedule("tick"));
        Assert.False(bench.Queue.Unschedule("tick"));
        bench.Clock.Advance(TimeSpan.FromHours(1));
        await bench.Round();
        Assert.Equal(2, bench.Queue.List(new WorkQuery()).Total);
    }

    [Fact]
    public void MissedTimes_AreMadeUpForOnce_AndRunsDoNotPileUp()
    {
        using var bench = new Bench();
        bench.Queue.Schedule(Every(TimeSpan.FromMinutes(1)));

        bench.Clock.Advance(TimeSpan.FromHours(10));
        bench.Step();
        Assert.Equal(1, bench.Queue.List(new WorkQuery()).Total);

        // Nothing handles it, so the first one is still waiting.
        bench.Clock.Advance(TimeSpan.FromMinutes(1));
        bench.Step();
        Assert.Equal(1, bench.Queue.List(new WorkQuery()).Total);
    }

    [Fact]
    public void SettingTheSameScheduleAgain_DoesNotPostponeIt_ButNewTimesDo()
    {
        using var bench = new Bench();
        var first = bench.Queue.Schedule(Every(TimeSpan.FromMinutes(10)));

        bench.Clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(first.NextAt, bench.Queue.Schedule(Every(TimeSpan.FromMinutes(10))).NextAt);
        Assert.Equal(bench.Clock.GetUtcNow().AddMinutes(20), bench.Queue.Schedule(Every(TimeSpan.FromMinutes(20))).NextAt);
        Assert.Single(bench.Queue.Schedules());
    }

    [Fact]
    public void ACronExpression_GivesTimesOfDay()
    {
        using var bench = new Bench();
        var schedule = new WorkSchedule { Id = "daily", Cron = "30 14 * * *", Request = Bench.Request("report") };

        Assert.Equal(new DateTimeOffset(2026, 12, 23, 14, 30, 0, TimeSpan.Zero), bench.Queue.Schedule(schedule).NextAt);
        bench.Clock.Advance(TimeSpan.FromHours(6));
        bench.Step();
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 14, 30, 0, TimeSpan.Zero), bench.Queue.Schedules().Single().NextAt);
    }

    [Fact]
    public void SchedulesThatMakeNoSense_AreRefused()
    {
        using var bench = new Bench();
        var good = Every(TimeSpan.FromMinutes(1));

        Assert.Throws<ArgumentException>(() => bench.Queue.Schedule(good with { Every = null }));
        Assert.Throws<ArgumentException>(() => bench.Queue.Schedule(good with { Cron = "* * * * *" }));
        Assert.Throws<ArgumentException>(() => bench.Queue.Schedule(good with { Every = TimeSpan.Zero }));
        Assert.Throws<ArgumentException>(() => bench.Queue.Schedule(good with { Every = null, Cron = "every day" }));
        Assert.Throws<ArgumentException>(() => bench.Queue.Schedule(good with { Every = null, Cron = "0 0 30 2 *" }));
        Assert.Throws<ArgumentException>(() =>
            bench.Queue.Schedule(good with { Request = Bench.Request("x", null, r => r with { Id = "fixed" }) }));
        Assert.Empty(bench.Queue.Schedules());
    }
}
