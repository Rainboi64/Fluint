//
// LookingCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Text;
using System.Threading;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Work;

namespace Fluint.Work.Commands;

[Command("work-queues", "Lists the job queues and how many jobs each has in every state.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class WorkQueues(ModulePacket packet) : WorkCommand<NoArguments>(packet)
{
    public override CommandResult Run(NoArguments arguments)
    {
        var queues = Queue.Queues();
        var states = Enum.GetValues<WorkState>();

        var data = queues.Select(queue => new
        {
            name = queue.Name,
            paused = queue.Paused,
            concurrency = queue.Options.Concurrency,
            persistence = WorkText.Lower(queue.Options.Persistence),
            counts = states.ToDictionary(state => WorkText.Lower(state), queue.Count),
            missingHandlers = queue.MissingHandlers
        }).ToArray();

        if (queues.Count == 0)
        {
            return CommandResult.Ok(data, "There are no job queues yet. One appears when a job is added to it.");
        }

        var text = WorkText.Table(["queue", "slots", "kept", .. states.Select(state => WorkText.Lower(state))],
            queues.Select(queue => (object[])
            [
                queue.Paused ? $"{queue.Name} (paused)" : queue.Name, queue.Options.Concurrency,
                WorkText.Lower(queue.Options.Persistence), .. states.Select(state => (object)queue.Count(state))
            ]));

        foreach (var queue in queues.Where(queue => queue.MissingHandlers.Count > 0))
        {
            text += $"\n'{queue.Name}' has jobs that no loaded module handles: {string.Join(", ", queue.MissingHandlers)}";
        }

        return CommandResult.Ok(data, text);
    }
}

[Command("work-list", "Lists queued jobs, newest first.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class WorkList(ModulePacket packet) : WorkCommand<WorkList.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        var page = Queue.List(new WorkQuery
        {
            Queue = arguments.Queue, States = arguments.State, Name = arguments.Name, SessionId = arguments.Session,
            Offset = arguments.Offset, Limit = arguments.Limit
        });

        var text = page.Total == 0
            ? "No jobs."
            : WorkText.Table(["id", "queue", "name", "state", "progress", "asked by", "added", "error"],
                  page.Items.Select(item => (object[])
                  [
                      item.Id, item.Queue, item.Name, WorkText.Lower(item.State), WorkText.Text(item.Progress),
                      $"{WorkText.Lower(item.Origin.Kind)} {item.Origin.Name}".Trim(), WorkText.Time(item.AddedAt),
                      item.Error
                  ]))
              + $"\n{page.Items.Count} of {page.Total}";

        return CommandResult.Ok(new { total = page.Total, jobs = page.Items.Select(WorkText.Summary).ToArray() }, text);
    }

    public sealed class Arguments
    {
        [Parameter("Only this queue.")]
        public string Queue { get; init; }

        [Parameter("Only jobs in this state. May be given more than once.")]
        public WorkState[] State { get; init; } = [];

        [Parameter("Only jobs with this name.")]
        public string Name { get; init; }

        [Parameter("Only jobs asked for by this session.")]
        public string Session { get; init; }

        [Parameter("How many to skip, for the next page.", Minimum = 0)]
        public int Offset { get; init; }

        [Parameter("How many to show.", Minimum = 1, Maximum = WorkQuery.MaxLimit)]
        public int Limit { get; init; } = 20;
    }
}

// Restricted: the data of a job can be anything, such as what somebody said to the assistant. Lists leave it out.
[Command("work-show", "Shows everything about one queued job: data, result, error and log.",
    Access = CommandAccess.Read, Restricted = true)]
[CommandThread(CommandThread.Caller)]
public class WorkShow(ModulePacket packet) : WorkCommand<WorkShow.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        if (Queue.Get(arguments.Id) is not { } item)
        {
            return WorkText.NotFound(arguments.Id);
        }

        var log = Queue.Logs(item.Id, arguments.LogLines);
        var children = Queue.List(new WorkQuery { ParentId = item.Id, OldestFirst = true, Limit = WorkQuery.MaxLimit })
            .Items;

        var text = new StringBuilder();
        Line("job", $"{item.Id} ({item.Name}) in '{item.Queue}'");
        Line("state", WorkText.Lower(item.State) + (item.CancelRequested ? ", asked to stop" : ""));
        Line("asked by", $"{WorkText.Lower(item.Origin.Kind)} {item.Origin.Name} {item.Origin.SessionId}".TrimEnd());
        Line("priority", item.Priority.ToString());
        Line("attempts", $"{item.FailedAttempts} of {item.MaxAttempts} failed; started {item.Starts} time(s)");
        Line("data", WorkText.Text(item.Data));
        Line("progress", WorkText.Text(item.Progress));
        Line("result", WorkText.Text(item.Result));
        Line("schedule", item.ScheduleId);
        Line("parent", item.ParentId);
        Line("children", string.Join(", ", children.Select(child => $"{child.Id} {WorkText.Lower(child.State)}")));
        Line("added", WorkText.Time(item.AddedAt));
        Line("due", WorkText.Time(item.RunAt));
        Line("started", WorkText.Time(item.StartedAt));
        Line("finished", WorkText.Time(item.FinishedAt));
        Line("error", item.ErrorDetails ?? item.Error);

        foreach (var line in log)
        {
            Line("log", $"{WorkText.Time(line.Time)}  {line.Message}");
        }

        return CommandResult.Ok(new
        {
            job = WorkText.Summary(item),
            data = item.Data,
            result = item.Result,
            errorDetails = item.ErrorDetails,
            priority = item.Priority,
            starts = item.Starts,
            stalls = item.Stalls,
            cancelRequested = item.CancelRequested,
            parentId = item.ParentId,
            scheduleId = item.ScheduleId,
            runAt = item.RunAt,
            startedAt = item.StartedAt,
            children = children.Select(WorkText.Summary).ToArray(),
            log = log.Select(line => new { time = line.Time, message = line.Message }).ToArray()
        }, text.ToString().TrimEnd());

        void Line(string label, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                text.Append($"{label,-9} {value}\n");
            }
        }
    }

    public sealed class Arguments
    {
        [Parameter("The job's id.")]
        public required string Id { get; init; }

        [Parameter("How many of the newest log lines to show.", Minimum = 0, Maximum = 1000)]
        public int LogLines { get; init; } = 50;
    }
}

// Restricted like work-show: a handler may log anything.
[Command("work-logs", "Shows the log of one queued job, oldest line first.",
    Access = CommandAccess.Read, Restricted = true)]
[CommandThread(CommandThread.Caller)]
public class WorkLogs(ModulePacket packet) : WorkCommand<WorkLogs.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        if (Queue.Get(arguments.Id) is not { } item)
        {
            return WorkText.NotFound(arguments.Id);
        }

        var log = Queue.Logs(item.Id, arguments.Lines);

        return CommandResult.Ok(log.Select(line => new { time = line.Time, message = line.Message }).ToArray(),
            log.Count == 0
                ? $"Job {item.Id} has logged nothing."
                : string.Join('\n', log.Select(line => $"{WorkText.Time(line.Time)}  {line.Message}")));
    }

    public sealed class Arguments
    {
        [Parameter("The job's id.")]
        public required string Id { get; init; }

        [Parameter("How many of the newest lines to show.", Minimum = 1, Maximum = 1000)]
        public int Lines { get; init; } = 1000;
    }
}

[Command("work-handlers", "Lists the kinds of jobs that can run: the names work-add accepts.",
    Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class WorkHandlers(ModulePacket packet) : WorkCommand<NoArguments>(packet)
{
    // The base class keeps its packet to itself.
    private readonly ModulePacket _modules = packet;

    public override CommandResult Run(NoArguments arguments)
    {
        // Asked for every time, because modules can be replaced while the program runs.
        var handlers = _modules.GetInstances<IWorkHandler>()
            .Select(handler => new { name = handler.Name, module = handler.GetType().Assembly.GetName().Name })
            .OrderBy(handler => handler.name, StringComparer.Ordinal)
            .ToArray();

        return CommandResult.Ok(handlers, handlers.Length == 0
            ? "No loaded module handles jobs."
            : WorkText.Table(["job", "module"], handlers.Select(handler => (object[])[handler.name, handler.module])));
    }
}

// Dangerous by the rule for commands that block for a long time.
[Command("work-wait", "Waits until a queued job has finished and shows how it ended.",
    Access = CommandAccess.Dangerous)]
[CommandThread(CommandThread.Caller)]
public class WorkWait(ModulePacket packet) : WorkCommand<WorkWait.Arguments>(packet)
{
    public override CommandResult Run(Arguments arguments)
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(arguments.Timeout));
        WorkItem item;

        try
        {
            // Blocking is what this command is for, and it runs on the caller's thread, never on the main one.
            item = Queue.WaitAsync(arguments.Id, patience.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (patience.IsCancellationRequested)
        {
            return CommandResult.Error(
                $"Job '{arguments.Id}' has not finished after {arguments.Timeout} seconds. It carries on.");
        }

        if (item is null)
        {
            return WorkText.NotFound(arguments.Id);
        }

        var data = new { job = WorkText.Summary(item), result = item.Result };
        var text = $"Job {item.Id} ({item.Name}) {WorkText.Lower(item.State)}";

        return item.State == WorkState.Completed
            ? CommandResult.Ok(data, item.Result is null ? $"{text}." : $"{text}: {WorkText.Text(item.Result)}")
            : new CommandResult(CommandStatus.Failure, data, item.Error is null ? $"{text}." : $"{text}: {item.Error}");
    }

    public sealed class Arguments
    {
        [Parameter("The job's id.")]
        public required string Id { get; init; }

        [Parameter("How long to wait at most, in seconds.", Minimum = 0, Maximum = 3600)]
        public double Timeout { get; init; } = 60;
    }
}

[Command("work-schedules", "Lists the repeating jobs.", Access = CommandAccess.Read)]
[CommandThread(CommandThread.Caller)]
public class WorkSchedules(ModulePacket packet) : WorkCommand<NoArguments>(packet)
{
    public override CommandResult Run(NoArguments arguments)
    {
        var schedules = Queue.Schedules();

        var data = schedules.Select(schedule => new
        {
            id = schedule.Id, name = schedule.Request.Name, queue = schedule.Request.Queue,
            everySeconds = schedule.Every?.TotalSeconds, cron = schedule.Cron, nextAt = schedule.NextAt,
            lastAt = schedule.LastAt
        }).ToArray();

        return CommandResult.Ok(data, schedules.Count == 0
            ? "There are no repeating jobs."
            : WorkText.Table(["id", "job", "queue", "times", "next", "last"], schedules.Select(schedule => (object[])
            [
                schedule.Id, schedule.Request.Name, schedule.Request.Queue,
                schedule.Cron ?? $"every {schedule.Every}", WorkText.Time(schedule.NextAt),
                WorkText.Time(schedule.LastAt)
            ])));
    }
}
