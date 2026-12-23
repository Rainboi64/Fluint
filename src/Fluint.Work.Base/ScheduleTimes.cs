//
// ScheduleTimes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Cronos;
using Fluint.Layer.Work;

namespace Fluint.Work.Base;

/// <summary>
///     Works out when a repeating job is due.
/// </summary>
internal static class ScheduleTimes
{
    private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1);

    /// <exception cref="ArgumentException">The schedule makes no sense.</exception>
    public static void Validate(WorkSchedule schedule)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schedule.Id, nameof(schedule.Id));
        ArgumentNullException.ThrowIfNull(schedule.Request, nameof(schedule.Request));

        if (schedule.Every is null == schedule.Cron is null)
        {
            throw new ArgumentException("A repeating job needs either an interval or a cron expression, not both.");
        }

        if (schedule.Every < Shortest)
        {
            throw new ArgumentException($"The interval must be at least {Shortest.TotalSeconds} second.");
        }

        if (schedule.Request.Id is not null || schedule.Request.Delay != TimeSpan.Zero
                                            || schedule.Request.Children.Count > 0)
        {
            throw new ArgumentException("The job of a schedule cannot have an id, a delay or children.");
        }

        if (schedule.Cron is not null)
        {
            Parse(schedule.Cron);
        }
    }

    /// <summary>
    ///     The first time after <paramref name="now" />, however many were missed since the schedule's
    ///     <see cref="WorkSchedule.NextAt" />. Null when there is none, such as a 30th of February.
    /// </summary>
    public static DateTimeOffset? Next(WorkSchedule schedule, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (schedule.Cron is not null)
        {
            return Parse(schedule.Cron).GetNextOccurrence(now, zone);
        }

        var every = schedule.Every!.Value;

        if (schedule.NextAt == default)
        {
            return now + every;
        }

        // Counted from the planned time and not from now, so a run that started late does not push back all
        // the ones after it.
        var missed = now < schedule.NextAt ? 0 : (now - schedule.NextAt).Ticks / every.Ticks + 1;
        return schedule.NextAt + every * missed;
    }

    private static CronExpression Parse(string cron)
    {
        try
        {
            var fields = cron.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
            return CronExpression.Parse(cron, fields == 6 ? CronFormat.IncludeSeconds : CronFormat.Standard);
        }
        catch (CronFormatException exception)
        {
            throw new ArgumentException($"'{cron}' is not a cron expression: {exception.Message}", exception);
        }
    }
}
