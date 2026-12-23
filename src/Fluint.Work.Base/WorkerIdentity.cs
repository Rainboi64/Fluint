//
// WorkerIdentity.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Fluint.Work.Base;

/// <summary>
///     The name a queue signs its running jobs with, <c>process id:process start time:random</c>, and the
///     question that name exists to answer: is the process that was running this job still there?
/// </summary>
/// <remarks>
///     BullMQ cannot ask that, because its workers are on other machines. Its workers renew a lock every few
///     seconds and a job whose lock runs out is stalled, so recovery takes up to half a minute. Every worker of
///     a Fluint database is a process on this computer, so the operating system knows at once, and nothing has
///     to be renewed while a job runs.
/// </remarks>
internal static class WorkerIdentity
{
    public static string Create()
    {
        using var process = Process.GetCurrentProcess();
        return string.Create(CultureInfo.InvariantCulture,
            $"{process.Id}:{StartTime(process)}:{Guid.NewGuid().ToString("N")[..8]}");
    }

    public static bool IsAlive(string worker)
    {
        var parts = (worker ?? "").Split(':');

        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var startTime))
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(id);

            // Process ids are reused, so the start time has to match as well. Some systems work it out from
            // clock ticks and are a little off each time.
            return Math.Abs(StartTime(process) - startTime) < 2000;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                              or Win32Exception)
        {
            // No such process, it ended just now, or it belongs to another user and so is not Fluint.
            return false;
        }
    }

    private static long StartTime(Process process)
    {
        return new DateTimeOffset(process.StartTime).ToUnixTimeMilliseconds();
    }
}
