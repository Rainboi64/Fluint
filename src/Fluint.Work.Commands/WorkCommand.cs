//
// WorkCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Miscellaneous;
using Fluint.Layer.Work;

namespace Fluint.Work.Commands;

/// <summary>
///     What the job commands share. They only translate between words and <see cref="IWorkQueue" />; every rule
///     about jobs is in the queue.
/// </summary>
/// <remarks>
///     All of them run on the caller's thread: the queue may be called from any thread, and there is no reason
///     to make a frame wait for the database.
/// </remarks>
public abstract class WorkCommand<TArguments>(ModulePacket packet) : Command<TArguments> where TArguments : class
{
    // Looked up when a command runs. Commands are all built together, and at that point the queue must not be
    // asked for yet.
    protected IWorkQueue Queue => packet.GetSingleton<IWorkQueue>();

    // Who a new job is recorded for: the person at the console, or the agent and its session.
    protected WorkOrigin Origin => Context.Caller is { Kind: CommandCallerKind.Agent } agent
        ? new WorkOrigin(WorkOriginKind.Agent, agent.Name, agent.Session)
        : WorkOrigin.Console;
}

/// <summary>
///     How jobs are shown: as text for a person, and as plain values for a program.
/// </summary>
internal static class WorkText
{
    public static CommandResult NotFound(string id, string otherwise = null)
    {
        return CommandResult.Error($"There is no job '{id}'{(otherwise is null ? "" : $", or {otherwise}")}.");
    }

    /// <summary>The short form used in lists. It leaves out the data and the result, which can be large.</summary>
    public static object Summary(WorkItem item)
    {
        return new
        {
            id = item.Id,
            queue = item.Queue,
            name = item.Name,
            state = Lower(item.State),
            progress = item.Progress,
            failedAttempts = item.FailedAttempts,
            maxAttempts = item.MaxAttempts,
            error = item.Error,
            origin = new { kind = Lower(item.Origin.Kind), name = item.Origin.Name, sessionId = item.Origin.SessionId },
            addedAt = item.AddedAt,
            finishedAt = item.FinishedAt
        };
    }

    public static string Table(IReadOnlyList<string> columns, IEnumerable<object[]> rows)
    {
        var table = new ConsoleTable(columns.ToArray());

        foreach (var row in rows)
        {
            table.AddRow(row.Select(cell => (object)Cell(cell)).ToArray());
        }

        return table.ToMarkDownString().TrimEnd();
    }

    public static string Lower<T>(T value) where T : struct, Enum
    {
        return value.ToString().ToLowerInvariant();
    }

    public static string Time(DateTimeOffset? time)
    {
        return time?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "";
    }

    public static string Text(JsonElement? json)
    {
        return json is { ValueKind: not JsonValueKind.Undefined } value ? value.GetRawText() : "";
    }

    private static string Cell(object value)
    {
        const int longest = 60;
        // A line break inside a cell would break the table apart.
        var text = (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Replace("\r", "").Replace('\n', ' ');
        return text.Length <= longest ? text : text[..(longest - 1)] + "…";
    }
}
