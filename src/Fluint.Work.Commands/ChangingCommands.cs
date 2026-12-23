//
// ChangingCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Work;

namespace Fluint.Work.Commands;

// Dangerous: a handler can do anything, such as open a file the caller names.
[Command("work-add", "Adds a job to a queue. A module's handler runs it in the background.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class WorkAdd(ModulePacket packet) : WorkCommand<WorkAdd.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        if (!WorkData.TryParse(arguments.Data, out var data, out var problem))
        {
            return problem;
        }

        var wait = TimeSpan.FromSeconds(arguments.Backoff);

        // An impossible combination makes the queue throw with a message for people, which the runner shows.
        var (item, added) = Queue.Add(new WorkRequest
        {
            Name = arguments.Name,
            Data = data,
            Queue = arguments.Queue,
            Id = arguments.Id,
            ReplaceFinished = arguments.Replace,
            Priority = arguments.Priority,
            Delay = TimeSpan.FromSeconds(arguments.Delay),
            Attempts = arguments.Attempts,
            Backoff = wait == TimeSpan.Zero ? null
                : arguments.Exponential ? WorkBackoff.Exponential(wait)
                : WorkBackoff.Fixed(wait),
            Origin = WorkOrigin.Console
        });

        return CommandResult.Ok(new { added, job = WorkText.Summary(item) }, added
            ? $"Added job {item.Id} to '{item.Queue}'."
            : $"Job {item.Id} already exists and is {WorkText.Lower(item.State)}, so nothing was added.");
    }

    public sealed class Arguments
    {
        [Parameter("The name of the job, which decides the handler that runs it.")]
        public required string Name { get; init; }

        [Parameter("The job's data as JSON, such as {\"path\":\"castle.obj\"}. On the console, write it without " +
                   "spaces between the parts.")]
        public string Data { get; init; }

        [Parameter("The queue to add it to.")]
        public string Queue { get; init; } = WorkRequest.DefaultQueue;

        [Parameter("An id of your own. While a job with that id exists, no second one is added.")]
        public string Id { get; init; }

        [Parameter("With an id: replace the job that has it if that one has finished.")]
        public bool Replace { get; init; }

        [Parameter("Lower runs first.")]
        public int Priority { get; init; }

        [Parameter("How long to wait before starting it, in seconds.", Minimum = 0, Maximum = 31_536_000)]
        public double Delay { get; init; }

        [Parameter("How often it may be tried before it counts as failed.", Minimum = 1)]
        public int Attempts { get; init; } = 1;

        [Parameter("How long to wait between attempts, in seconds.", Minimum = 0, Maximum = 86_400)]
        public double Backoff { get; init; }

        [Parameter("Double the wait after every attempt.")]
        public bool Exponential { get; init; }
    }
}

internal static class WorkData
{
    public static bool TryParse(string text, out JsonElement data, out CommandResult problem)
    {
        data = default;
        problem = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        try
        {
            data = JsonElement.Parse(text);
            return true;
        }
        catch (JsonException exception)
        {
            problem = CommandResult.Error($"The data is not valid JSON: {exception.Message}");
            return false;
        }
    }
}

/// <summary>For the commands that take nothing but a job.</summary>
public sealed class JobArguments
{
    [Parameter("The job's id.")]
    public required string Id { get; init; }
}

// Dangerous for the same reason as work-add: it makes a handler run.
[Command("work-retry", "Runs a finished job again.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class WorkRetry(ModulePacket packet) : WorkCommand<JobArguments>(packet)
{
    public override CommandResult Run(JobArguments arguments)
    {
        return Queue.Retry(arguments.Id) is { } item
            ? CommandResult.Ok(WorkText.Summary(item), $"Job {item.Id} is {WorkText.Lower(item.State)} again.")
            : WorkText.NotFound(arguments.Id, "it has not finished");
    }
}

[Command("work-cancel", "Cancels a job and its children. A running one is asked to stop.",
    Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class WorkCancel(ModulePacket packet) : WorkCommand<JobArguments>(packet)
{
    public override CommandResult Run(JobArguments arguments)
    {
        return Queue.Cancel(arguments.Id) is { } item
            ? CommandResult.Ok(WorkText.Summary(item), item.State == WorkState.Active
                ? $"Job {item.Id} was asked to stop."
                : $"Job {item.Id} is cancelled.")
            : WorkText.NotFound(arguments.Id, "it has already finished");
    }
}

// Not dangerous, unlike work-retry: the job was going to run anyway, this only moves it forward.
[Command("work-promote", "Runs a delayed job now instead of later.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class WorkPromote(ModulePacket packet) : WorkCommand<JobArguments>(packet)
{
    public override CommandResult Run(JobArguments arguments)
    {
        return Queue.Promote(arguments.Id) is { } item
            ? CommandResult.Ok(WorkText.Summary(item), $"Job {item.Id} no longer waits for its time.")
            : WorkText.NotFound(arguments.Id, "it is not delayed");
    }
}

// Dangerous for the same reason as work-clean.
[Command("work-remove", "Deletes one job and its log.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class WorkRemove(ModulePacket packet) : WorkCommand<JobArguments>(packet)
{
    public override CommandResult Run(JobArguments arguments)
    {
        return Queue.Remove(arguments.Id)
            ? CommandResult.Text($"Job {arguments.Id} is deleted.")
            : WorkText.NotFound(arguments.Id, "it is running, or an unfinished parent needs it");
    }
}

/// <summary>For the commands that take nothing but a queue.</summary>
public sealed class QueueArguments
{
    [Parameter("The queue.")]
    public required string Queue { get; init; }
}

[Command("work-pause", "Starts no more jobs from a queue. Running ones carry on.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class WorkPause(ModulePacket packet) : WorkCommand<QueueArguments>(packet)
{
    public override CommandResult Run(QueueArguments arguments)
    {
        Queue.Pause(arguments.Queue);
        return CommandResult.Text($"'{arguments.Queue}' is paused, also after a restart, until work-resume.");
    }
}

[Command("work-resume", "Lets a paused queue start jobs again.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class WorkResume(ModulePacket packet) : WorkCommand<QueueArguments>(packet)
{
    public override CommandResult Run(QueueArguments arguments)
    {
        Queue.Resume(arguments.Queue);
        return CommandResult.Text($"'{arguments.Queue}' starts jobs again.");
    }
}

// Dangerous: it can delete work that has not been done yet, and there is no undo.
[Command("work-clean", "Deletes the jobs of a queue that are in one state.", Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class WorkClean(ModulePacket packet) : WorkCommand<WorkClean.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        if (arguments.State == WorkState.Active)
        {
            return CommandResult.Error("Running jobs cannot be deleted. Cancel them first.");
        }

        var deleted = Queue.Clean(arguments.Queue, arguments.State, TimeSpan.FromSeconds(arguments.OlderThan));
        return CommandResult.Ok(new { deleted }, $"Deleted {deleted} job(s).");
    }

    public sealed class Arguments
    {
        [Parameter("The queue.")]
        public required string Queue { get; init; }

        [Parameter("Which jobs to delete.")]
        public WorkState State { get; init; } = WorkState.Completed;

        [Parameter("Only jobs that finished, or if unfinished were added, at least this many seconds ago.",
            Minimum = 0, Maximum = 31_536_000)]
        public double OlderThan { get; init; }
    }
}

// Dangerous for the same reason as work-add.
[Command("work-schedule", "Adds a job again and again, at an interval or at the times of a cron expression.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class WorkScheduleCommand(ModulePacket packet) : WorkCommand<WorkScheduleCommand.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        if (!WorkData.TryParse(arguments.Data, out var data, out var problem))
        {
            return problem;
        }

        var schedule = Queue.Schedule(new WorkSchedule
        {
            Id = arguments.Id,
            Every = arguments.Every is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
            Cron = arguments.Cron,
            Request = new WorkRequest
            {
                Name = arguments.Name, Data = data, Queue = arguments.Queue, Origin = WorkOrigin.Console
            }
        });

        return CommandResult.Ok(new { id = schedule.Id, nextAt = schedule.NextAt },
            $"'{schedule.Id}' runs next at {WorkText.Time(schedule.NextAt)}.");
    }

    public sealed class Arguments
    {
        [Parameter("The id of the schedule. Using one that exists changes it.")]
        public required string Id { get; init; }

        [Parameter("The name of the job to add each time.")]
        public required string Name { get; init; }

        [Parameter("The job's data as JSON.")]
        public string Data { get; init; }

        [Parameter("The queue to add it to.")]
        public string Queue { get; init; } = WorkRequest.DefaultQueue;

        [Parameter("The time between runs, in seconds. Give this or a cron expression.",
            Minimum = 1, Maximum = 31_536_000)]
        public double? Every { get; init; }

        [Parameter("Minute, hour, day of month, month and day of week in local time, such as \"0 9 * * 1-5\".")]
        public string Cron { get; init; }
    }
}

[Command("work-unschedule", "Stops a repeating job.", Access = CommandAccess.Write)]
[CommandThread(CommandThread.Caller)]
public class WorkUnschedule(ModulePacket packet) : WorkCommand<WorkUnschedule.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        return Queue.Unschedule(arguments.Id)
            ? CommandResult.Text($"'{arguments.Id}' does not repeat any more.")
            : CommandResult.Error($"There is no repeating job '{arguments.Id}'.");
    }

    public sealed class Arguments
    {
        [Parameter("The id of the schedule.")]
        public required string Id { get; init; }
    }
}
