//
// SqliteWorkStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fluint.Layer.Storage;
using Fluint.Layer.Work;
using Microsoft.Data.Sqlite;

namespace Fluint.Storage;

/// <summary>
///     <see cref="IWorkStore" /> on SQLite tables. The same class serves both kinds of queue: durable jobs live in
///     the application database file, memory-only ones in a database that exists only in memory (see
///     <see cref="SqliteDatabase.OpenInMemory" />), so there is one set of rules and not two to keep alike.
/// </summary>
public sealed partial class SqliteWorkStore : IWorkStore
{
    /// <summary>
    ///     <para>
    ///         <c>AUTOINCREMENT</c> means a number is never given out twice, even after the newest job was deleted;
    ///         the numbers double as job ids, and an old id must not start to mean a different job.
    ///     </para>
    ///     <para>
    ///         <c>work_item_next</c> lists the waiting jobs of each queue in the order they are to run, so taking
    ///         the next one means reading the first entry and not sorting the table. It also contains the name, so
    ///         finding which handlers are needed does not touch the table at all.
    ///     </para>
    /// </summary>
    public const string TablesSql = """
        CREATE TABLE work_item (
            seq              INTEGER PRIMARY KEY AUTOINCREMENT,
            id               TEXT NOT NULL UNIQUE,
            queue            TEXT NOT NULL,
            name             TEXT NOT NULL,
            data             TEXT NOT NULL CHECK (json_valid(data)),
            state            TEXT NOT NULL CHECK (state IN
                             ('waiting', 'delayed', 'blocked', 'active', 'completed', 'failed', 'cancelled')),
            priority         INTEGER NOT NULL,
            max_attempts     INTEGER NOT NULL,
            backoff_kind     TEXT,
            backoff_ms       INTEGER,
            failed_attempts  INTEGER NOT NULL DEFAULT 0,
            starts           INTEGER NOT NULL DEFAULT 0,
            stalls           INTEGER NOT NULL DEFAULT 0,
            progress         TEXT CHECK (progress IS NULL OR json_valid(progress)),
            result           TEXT CHECK (result IS NULL OR json_valid(result)),
            error            TEXT,
            error_details    TEXT,
            origin_kind      TEXT NOT NULL,
            origin_name      TEXT,
            session_id       TEXT,
            parent_id        TEXT REFERENCES work_item (id) ON DELETE SET NULL,
            schedule_id      TEXT,
            worker           TEXT,
            cancel_requested INTEGER NOT NULL DEFAULT 0,
            added_at         TEXT NOT NULL,
            run_at           TEXT,
            started_at       TEXT,
            finished_at      TEXT
        ) STRICT;

        CREATE INDEX work_item_next ON work_item (state, queue, priority, seq, name);
        CREATE INDEX work_item_delayed ON work_item (run_at) WHERE state = 'delayed';
        CREATE INDEX work_item_parent ON work_item (parent_id) WHERE parent_id IS NOT NULL;
        CREATE INDEX work_item_schedule ON work_item (schedule_id) WHERE schedule_id IS NOT NULL;

        CREATE TABLE work_log (
            seq     INTEGER PRIMARY KEY,
            item_id TEXT NOT NULL REFERENCES work_item (id) ON DELETE CASCADE,
            time    TEXT NOT NULL,
            message TEXT NOT NULL
        ) STRICT;

        CREATE INDEX work_log_item ON work_log (item_id, seq);

        CREATE TABLE work_paused_queue (
            queue TEXT PRIMARY KEY
        ) STRICT;

        CREATE TABLE work_schedule (
            id       TEXT PRIMARY KEY,
            request  TEXT NOT NULL CHECK (json_valid(request)),
            every_ms INTEGER,
            cron     TEXT,
            next_at  TEXT NOT NULL,
            last_at  TEXT
        ) STRICT;
        """;

    public const int MaxLogLines = 1000;

    private const string Columns =
        """
        seq, id, queue, name, data, state, priority, max_attempts, backoff_kind, backoff_ms, failed_attempts,
        starts, stalls, progress, result, error, error_details, origin_kind, origin_name, session_id, parent_id,
        schedule_id, worker, cancel_requested, added_at, run_at, started_at, finished_at
        """;

    private const string Finished = "('completed', 'failed', 'cancelled')";

    // A running job must not disappear under its worker, and a parent that has not run yet will want to read
    // the results of its children.
    private const string Deletable =
        $"""
        state <> 'active' AND NOT EXISTS (
            SELECT 1 FROM work_item AS parent
            WHERE parent.id = work_item.parent_id AND parent.state NOT IN {Finished})
        """;

    private const string HoldsClaim = "id = $id AND state = 'active' AND worker = $worker AND starts = $starts";

    private readonly SqliteDatabase _database;
    private readonly string _idPrefix;

    /// <param name="idPrefix">
    ///     Put in front of generated ids, so that two stores never hand out the same one. Empty or one letter.
    /// </param>
    public SqliteWorkStore(SqliteDatabase database, string idPrefix = "")
    {
        ArgumentNullException.ThrowIfNull(database);

        _database = database;
        _idPrefix = idPrefix;
    }

    // What generated ids look like, so nobody can take one in advance.
    [GeneratedRegex("^[a-z]?[0-9]+$")]
    private static partial Regex GeneratedId();

    // ---- adding ----

    public WorkAdded Add(WorkRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _database.Write(connection =>
        {
            if (FindBlocking(connection, request) is not { } existing)
            {
                return new WorkAdded(Insert(connection, request, null, null, now), true);
            }

            if (existing.Queue != request.Queue)
            {
                throw new InvalidOperationException(
                    $"The id '{request.Id}' belongs to a job in the queue '{existing.Queue}', so it cannot be " +
                    $"used in '{request.Queue}'.");
            }

            return new WorkAdded(existing, false);
        });
    }

    // The stored job that keeps this one from being added, if any.
    private static WorkItem? FindBlocking(SqliteConnection connection, WorkRequest request)
    {
        if (request.Id is null || Find(connection, request.Id) is not { } existing)
        {
            return null;
        }

        return request.ReplaceFinished && existing.State.IsFinished() && Delete(connection, existing.Id)
            ? null
            : existing;
    }

    private WorkItem Insert(SqliteConnection connection, WorkRequest request, string? parentId, string? scheduleId,
        DateTimeOffset now)
    {
        if (request.Id is not null && GeneratedId().IsMatch(request.Id))
        {
            throw new ArgumentException(
                $"'{request.Id}' looks like a generated job id. Choose one that is not just a number.");
        }

        var state = request.Children.Count > 0 ? WorkState.Blocked
            : request.Delay > TimeSpan.Zero ? WorkState.Delayed
            : WorkState.Waiting;

        // The generated id is the row number, which is only known once the row exists. Until then the row has a
        // random one; nobody can see it, because the transaction is not committed.
        var id = request.Id ?? Guid.NewGuid().ToString();
        var item = One(connection,
            $"""
             INSERT INTO work_item (id, queue, name, data, state, priority, max_attempts, backoff_kind, backoff_ms,
                                    origin_kind, origin_name, session_id, parent_id, schedule_id, added_at, run_at)
             VALUES ($id, $queue, $name, $data, $state, $priority, $maxAttempts, $backoffKind, $backoffMs,
                     $originKind, $originName, $sessionId, $parentId, $scheduleId, $now, $runAt)
             RETURNING {Columns}
             """,
            ("$id", id), ("$queue", request.Queue), ("$name", request.Name), ("$data", Json(request.Data)),
            ("$state", Text(state)), ("$priority", request.Priority), ("$maxAttempts", request.Attempts),
            ("$backoffKind", request.Backoff?.Kind.ToString()),
            ("$backoffMs", request.Backoff is null ? null : (long)request.Backoff.Delay.TotalMilliseconds),
            ("$originKind", request.Origin.Kind.ToString()), ("$originName", request.Origin.Name),
            ("$sessionId", request.Origin.SessionId), ("$parentId", parentId), ("$scheduleId", scheduleId),
            ("$now", Timestamp.Format(now)),
            ("$runAt", request.Delay > TimeSpan.Zero ? Timestamp.Format(now + request.Delay) : null))!;

        if (request.Id is null)
        {
            item = One(connection, $"UPDATE work_item SET id = $id WHERE seq = $seq RETURNING {Columns}",
                ("$id", _idPrefix + item.Sequence.ToString(CultureInfo.InvariantCulture)), ("$seq", item.Sequence))!;
        }

        foreach (var child in request.Children)
        {
            if (FindBlocking(connection, child) is not null)
            {
                throw new InvalidOperationException(
                    $"The child job id '{child.Id}' is already in use, so nothing was added.");
            }

            Insert(connection, child, item.Id, null, now);
        }

        return item;
    }

    // ---- running ----

    public WorkItem? Claim(string queue, IReadOnlyCollection<string> names, string worker, DateTimeOffset now)
    {
        // One statement finds the job and takes it, so two workers can never take the same one.
        return _database.Write(connection => One(connection,
            $"""
             UPDATE work_item
             SET state = 'active', worker = $worker, starts = starts + 1, started_at = $now
             WHERE seq = (
                 SELECT seq FROM work_item
                 WHERE state = 'waiting' AND queue = $queue AND name IN (SELECT value FROM json_each($names))
                 ORDER BY priority, seq
                 LIMIT 1)
             RETURNING {Columns}
             """,
            ("$queue", queue), ("$names", JsonSerializer.Serialize(names)), ("$worker", worker),
            ("$now", Timestamp.Format(now))));
    }

    public IReadOnlyList<WorkItem> Finish(WorkItem claim, WorkOutcome outcome, DateTimeOffset now)
    {
        return _database.Write<IReadOnlyList<WorkItem>>(connection =>
        {
            var current = One(connection, $"SELECT {Columns} FROM work_item WHERE {HoldsClaim}",
                ("$id", claim.Id), ("$worker", claim.Worker), ("$starts", claim.Starts));

            if (current is null)
            {
                return [];
            }

            var state = current.CancelRequested && !outcome.State.IsFinished() ? WorkState.Cancelled : outcome.State;
            var time = Timestamp.Format(now);

            var item = One(connection,
                $"""
                 UPDATE work_item SET
                     state = $state,
                     failed_attempts = failed_attempts + $attempt,
                     stalls = stalls + $stall,
                     progress = COALESCE($progress, progress),
                     result = $result,
                     error = CASE WHEN $state = 'completed' THEN NULL ELSE COALESCE($error, error) END,
                     error_details = CASE WHEN $state = 'completed' THEN NULL
                                          ELSE COALESCE($errorDetails, error_details) END,
                     run_at = $runAt,
                     finished_at = $finishedAt,
                     cancel_requested = 0
                 WHERE id = $id
                 RETURNING {Columns}
                 """,
                ("$id", current.Id), ("$state", Text(state)), ("$attempt", outcome.CountsAsAttempt ? 1 : 0),
                ("$stall", outcome.CountsAsStall ? 1 : 0),
                ("$progress", outcome.Progress is { } progress ? Json(progress) : null),
                ("$result", outcome.Result is { } result ? Json(result) : null),
                ("$error", outcome.Error), ("$errorDetails", outcome.ErrorDetails),
                ("$runAt", state == WorkState.Delayed && outcome.RunAt is { } runAt ? Timestamp.Format(runAt) : null),
                ("$finishedAt", state.IsFinished() ? time : null))!;

            var changed = new List<WorkItem> { item };
            UpdateParent(connection, item, time, changed);
            return changed;
        });
    }

    // Called after a job changed state. When it finished and a parent was waiting for it, the parent either
    // becomes ready (all its children are completed) or fails (this one did not complete).
    private static void UpdateParent(SqliteConnection connection, WorkItem child, string now, List<WorkItem> changed)
    {
        if (!child.State.IsFinished() || child.ParentId is null
                                      || Find(connection, child.ParentId) is not { State: WorkState.Blocked } parent)
        {
            return;
        }

        if (child.State != WorkState.Completed)
        {
            var reason = child.State == WorkState.Cancelled ? "was cancelled" : $"failed: {child.Error}";
            var failed = One(connection,
                $"""
                 UPDATE work_item SET state = 'failed', error = $error, finished_at = $now
                 WHERE id = $id RETURNING {Columns}
                 """,
                ("$id", parent.Id), ("$error", $"Child job {child.Id} ({child.Name}) {reason}"), ("$now", now))!;

            changed.Add(failed);
            UpdateParent(connection, failed, now, changed);
            return;
        }

        // Finds nothing to update as long as another child is not completed.
        var ready = One(connection,
            $"""
             UPDATE work_item SET state = CASE WHEN run_at > $now THEN 'delayed' ELSE 'waiting' END
             WHERE id = $id AND NOT EXISTS (
                 SELECT 1 FROM work_item AS child WHERE child.parent_id = $id AND child.state <> 'completed')
             RETURNING {Columns}
             """,
            ("$id", parent.Id), ("$now", now));

        if (ready is not null)
        {
            changed.Add(ready);
        }
    }

    public WorkItem? ReportProgress(WorkItem claim, JsonElement progress)
    {
        return _database.Write(connection => One(connection,
            $"UPDATE work_item SET progress = $progress WHERE {HoldsClaim} RETURNING {Columns}",
            ("$id", claim.Id), ("$worker", claim.Worker), ("$starts", claim.Starts), ("$progress", Json(progress))));
    }

    public void AppendLog(string id, string message, DateTimeOffset now)
    {
        _database.Write(connection =>
        {
            // SELECT ... WHERE instead of VALUES: if the job has been deleted there is nothing to insert, which
            // is fine, while a plain insert would fail on the foreign key.
            Run(connection,
                """
                INSERT INTO work_log (item_id, time, message)
                SELECT id, $now, $message FROM work_item WHERE id = $id
                """,
                ("$id", id), ("$now", Timestamp.Format(now)), ("$message", message));

            Run(connection,
                """
                DELETE FROM work_log
                WHERE item_id = $id AND seq <= (
                    SELECT seq FROM work_log WHERE item_id = $id ORDER BY seq DESC LIMIT 1 OFFSET $keep)
                """,
                ("$id", id), ("$keep", MaxLogLines));
        });
    }

    public IReadOnlyList<WorkItem> Active()
    {
        return _database.Read(connection =>
            Many(connection, $"SELECT {Columns} FROM work_item WHERE state = 'active' ORDER BY seq"));
    }

    public DateTimeOffset? PromoteDue(DateTimeOffset now)
    {
        // Looks before it writes: this is asked every time the queue wakes up, and usually nothing is due.
        var next = NextDelayed();

        if (next is null || next > now)
        {
            return next;
        }

        _database.Write(connection => Run(connection,
            "UPDATE work_item SET state = 'waiting' WHERE state = 'delayed' AND run_at <= $now",
            ("$now", Timestamp.Format(now))));

        return NextDelayed();
    }

    private DateTimeOffset? NextDelayed()
    {
        return _database.Read<DateTimeOffset?>(connection =>
        {
            using var command = connection.Command("SELECT MIN(run_at) FROM work_item WHERE state = 'delayed'");
            return command.ExecuteScalar() is string text ? Timestamp.Parse(text) : null;
        });
    }

    public IReadOnlyList<(string Queue, string Name)> WaitingNames()
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT DISTINCT queue, name FROM work_item WHERE state = 'waiting' ORDER BY queue, name");
            using var reader = command.ExecuteReader();

            var names = new List<(string, string)>();
            while (reader.Read())
            {
                names.Add((reader.GetString(0), reader.GetString(1)));
            }

            return names;
        });
    }

    // ---- managing ----

    public IReadOnlyList<WorkItem> Retry(string id, DateTimeOffset now)
    {
        return _database.Write(connection =>
        {
            var changed = new List<WorkItem>();
            RetryTree(connection, id, changed);
            return changed;
        });
    }

    private static void RetryTree(SqliteConnection connection, string id, List<WorkItem> changed)
    {
        if (Find(connection, id) is not { } item || !item.State.IsFinished())
        {
            return;
        }

        var position = changed.Count;

        foreach (var child in ChildrenOf(connection, id).Where(child => child.State != WorkState.Completed))
        {
            RetryTree(connection, child.Id, changed);
        }

        // Children first, so the question "is any of them unfinished?" has its final answer here.
        changed.Insert(position, One(connection,
            $"""
             UPDATE work_item SET
                 state = CASE WHEN EXISTS (
                     SELECT 1 FROM work_item AS child WHERE child.parent_id = $id AND child.state <> 'completed')
                     THEN 'blocked' ELSE 'waiting' END,
                 failed_attempts = 0, stalls = 0, progress = NULL, result = NULL, error = NULL,
                 error_details = NULL, run_at = NULL, finished_at = NULL
             WHERE id = $id
             RETURNING {Columns}
             """,
            ("$id", id))!);
    }

    public IReadOnlyList<WorkItem> Cancel(string id, DateTimeOffset now)
    {
        return _database.Write(connection =>
        {
            var changed = new List<WorkItem>();
            CancelTree(connection, id, Timestamp.Format(now), changed);

            if (changed.Count > 0)
            {
                UpdateParent(connection, changed[0], Timestamp.Format(now), changed);
            }

            return changed;
        });
    }

    private static void CancelTree(SqliteConnection connection, string id, string now, List<WorkItem> changed)
    {
        var item = One(connection,
            $"""
             UPDATE work_item SET
                 cancel_requested = CASE WHEN state = 'active' THEN 1 ELSE 0 END,
                 finished_at = CASE WHEN state = 'active' THEN NULL ELSE $now END,
                 state = CASE WHEN state = 'active' THEN 'active' ELSE 'cancelled' END
             WHERE id = $id AND state NOT IN {Finished}
             RETURNING {Columns}
             """,
            ("$id", id), ("$now", now));

        if (item is null)
        {
            return;
        }

        changed.Add(item);

        foreach (var child in ChildrenOf(connection, id))
        {
            CancelTree(connection, child.Id, now, changed);
        }
    }

    public WorkItem? Promote(string id)
    {
        return _database.Write(connection => One(connection,
            $"""
             UPDATE work_item SET state = 'waiting', run_at = NULL
             WHERE id = $id AND state = 'delayed' RETURNING {Columns}
             """,
            ("$id", id)));
    }

    public bool Remove(string id)
    {
        return _database.Write(connection => Delete(connection, id));
    }

    public int Clean(string queue, WorkState state, DateTimeOffset before, int keep = 0)
    {
        return _database.Write(connection => Clean(connection, queue, state, before, keep));
    }

    public void Trim(string queue, WorkState state, WorkRetention retention, DateTimeOffset now)
    {
        _database.Write(connection =>
        {
            // An age limit reaching back before the first year means "no limit".
            if (retention.MaxAge < now - DateTimeOffset.MinValue)
            {
                Clean(connection, queue, state, now - retention.MaxAge, 0);
            }

            Clean(connection, queue, state, DateTimeOffset.MaxValue, retention.MaxCount);
        });
    }

    private static int Clean(SqliteConnection connection, string queue, WorkState state, DateTimeOffset before,
        int keep)
    {
        return Run(connection,
            $"""
             DELETE FROM work_item
             WHERE queue = $queue AND state = $state AND COALESCE(finished_at, added_at) <= $before
               AND {Deletable}
               AND seq NOT IN (
                   SELECT seq FROM work_item WHERE queue = $queue AND state = $state
                   ORDER BY COALESCE(finished_at, added_at) DESC, seq DESC LIMIT $keep)
             """,
            ("$queue", queue), ("$state", Text(state)), ("$before", Timestamp.Format(before)), ("$keep", keep));
    }

    private static bool Delete(SqliteConnection connection, string id)
    {
        return Run(connection, $"DELETE FROM work_item WHERE id = $id AND {Deletable}", ("$id", id)) > 0;
    }

    public IReadOnlyCollection<string> PausedQueues()
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command("SELECT queue FROM work_paused_queue ORDER BY queue");
            using var reader = command.ExecuteReader();

            var queues = new List<string>();
            while (reader.Read())
            {
                queues.Add(reader.GetString(0));
            }

            return queues;
        });
    }

    public void SetPaused(string queue, bool paused)
    {
        _database.Write(connection => Run(connection,
            paused
                ? "INSERT INTO work_paused_queue (queue) VALUES ($queue) ON CONFLICT DO NOTHING"
                : "DELETE FROM work_paused_queue WHERE queue = $queue",
            ("$queue", queue)));
    }

    // ---- schedules ----

    public void SetSchedule(WorkSchedule schedule)
    {
        _database.Write(connection => Run(connection,
            """
            INSERT INTO work_schedule (id, request, every_ms, cron, next_at, last_at)
            VALUES ($id, $request, $everyMs, $cron, $nextAt, $lastAt)
            ON CONFLICT (id) DO UPDATE SET
                request = excluded.request, every_ms = excluded.every_ms, cron = excluded.cron,
                next_at = excluded.next_at, last_at = excluded.last_at
            """,
            ("$id", schedule.Id), ("$request", WorkJson.From(Storable(schedule.Request)).GetRawText()),
            ("$everyMs", schedule.Every is { } every ? (long)every.TotalMilliseconds : null),
            ("$cron", schedule.Cron), ("$nextAt", Timestamp.Format(schedule.NextAt)),
            ("$lastAt", schedule.LastAt is { } last ? Timestamp.Format(last) : null)));
    }

    // A JsonElement that was never set cannot be written as JSON; the value null can.
    private static WorkRequest Storable(WorkRequest request)
    {
        return request.Data.ValueKind == JsonValueKind.Undefined
            ? request with { Data = WorkJson.From(null!) }
            : request;
    }

    public bool RemoveSchedule(string id)
    {
        return _database.Write(connection =>
            Run(connection, "DELETE FROM work_schedule WHERE id = $id", ("$id", id)) > 0);
    }

    public IReadOnlyList<WorkSchedule> Schedules()
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT id, request, every_ms, cron, next_at, last_at FROM work_schedule ORDER BY id");
            using var reader = command.ExecuteReader();

            var schedules = new List<WorkSchedule>();
            while (reader.Read())
            {
                schedules.Add(new WorkSchedule
                {
                    Id = reader.GetString(0),
                    Request = WorkJson.To<WorkRequest>(ParseJson(reader.GetString(1))),
                    Every = reader.IsDBNull(2) ? null : TimeSpan.FromMilliseconds(reader.GetInt64(2)),
                    Cron = Nullable(reader, 3)!,
                    NextAt = Timestamp.Parse(reader.GetString(4)),
                    LastAt = Time(reader, 5)
                });
            }

            return schedules;
        });
    }

    public WorkItem? FireSchedule(WorkSchedule schedule, DateTimeOffset next, DateTimeOffset now)
    {
        return _database.Write(connection =>
        {
            // The old next_at is part of the condition: if two processes see the same time come due, the second
            // one finds it already moved on.
            var moved = Run(connection,
                "UPDATE work_schedule SET next_at = $next, last_at = $due WHERE id = $id AND next_at = $due",
                ("$id", schedule.Id), ("$next", Timestamp.Format(next)), ("$due", Timestamp.Format(schedule.NextAt)));

            if (moved == 0)
            {
                return null;
            }

            using var unfinished = connection.Command(
                $"SELECT EXISTS (SELECT 1 FROM work_item WHERE schedule_id = $id AND state NOT IN {Finished})",
                ("$id", schedule.Id));

            return Convert.ToInt64(unfinished.ExecuteScalar(), CultureInfo.InvariantCulture) == 1
                ? null
                : Insert(connection, schedule.Request, null, schedule.Id, now);
        });
    }

    // ---- looking ----

    public WorkItem? Get(string id)
    {
        return _database.Read(connection => Find(connection, id));
    }

    public WorkPage List(WorkQuery query)
    {
        // Conditions that were not asked for are switched off by their "IS NULL" half, which keeps the statement
        // a constant: nothing the caller supplies ever becomes part of the SQL text.
        const string where =
            """
            WHERE ($queue IS NULL OR queue = $queue)
              AND ($name IS NULL OR name = $name)
              AND ($states IS NULL OR state IN (SELECT value FROM json_each($states)))
              AND ($originKind IS NULL OR origin_kind = $originKind)
              AND ($sessionId IS NULL OR session_id = $sessionId)
              AND ($parentId IS NULL OR parent_id = $parentId)
            """;

        var states = query.States.Count == 0 ? null : JsonSerializer.Serialize(query.States.Select(Text));
        var order = query.OldestFirst ? "ASC" : "DESC";

        // One read, so the page and the total describe the same moment.
        return _database.Read(connection =>
        {
            using var count = connection.Command($"SELECT COUNT(*) FROM work_item {where}",
                ("$queue", query.Queue), ("$name", query.Name), ("$states", states),
                ("$originKind", query.OriginKind?.ToString()), ("$sessionId", query.SessionId),
                ("$parentId", query.ParentId));

            var items = Many(connection,
                $"SELECT {Columns} FROM work_item {where} ORDER BY seq {order} LIMIT $limit OFFSET $offset",
                ("$queue", query.Queue), ("$name", query.Name), ("$states", states),
                ("$originKind", query.OriginKind?.ToString()), ("$sessionId", query.SessionId),
                ("$parentId", query.ParentId), ("$limit", query.Limit), ("$offset", query.Offset));

            return new WorkPage(items, Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture));
        });
    }

    public IReadOnlyList<WorkLogLine> Logs(string id, int limit)
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command(
                """
                SELECT time, message FROM (
                    SELECT seq, time, message FROM work_log WHERE item_id = $id ORDER BY seq DESC LIMIT $limit)
                ORDER BY seq
                """,
                ("$id", id), ("$limit", limit));
            using var reader = command.ExecuteReader();

            var lines = new List<WorkLogLine>();
            while (reader.Read())
            {
                lines.Add(new WorkLogLine(Timestamp.Parse(reader.GetString(0)), reader.GetString(1)));
            }

            return lines;
        });
    }

    public IReadOnlyList<(string Queue, WorkState State, int Count)> Counts()
    {
        return _database.Read(connection =>
        {
            using var command = connection.Command(
                "SELECT queue, state, COUNT(*) FROM work_item GROUP BY state, queue");
            using var reader = command.ExecuteReader();

            var counts = new List<(string, WorkState, int)>();
            while (reader.Read())
            {
                counts.Add((reader.GetString(0), State(reader.GetString(1)), reader.GetInt32(2)));
            }

            return counts;
        });
    }

    // ---- rows ----

    private static WorkItem? Find(SqliteConnection connection, string id)
    {
        return One(connection, $"SELECT {Columns} FROM work_item WHERE id = $id", ("$id", id));
    }

    private static List<WorkItem> ChildrenOf(SqliteConnection connection, string id)
    {
        return Many(connection, $"SELECT {Columns} FROM work_item WHERE parent_id = $id ORDER BY seq", ("$id", id));
    }

    private static int Run(SqliteConnection connection, string sql,
        params ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        using var command = connection.Command(sql, parameters);
        return command.ExecuteNonQuery();
    }

    private static WorkItem? One(SqliteConnection connection, string sql,
        params ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        return Many(connection, sql, parameters).SingleOrDefault();
    }

    private static List<WorkItem> Many(SqliteConnection connection, string sql,
        params ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        using var command = connection.Command(sql, parameters);
        using var reader = command.ExecuteReader();

        var items = new List<WorkItem>();
        while (reader.Read())
        {
            items.Add(ReadItem(reader));
        }

        return items;
    }

    // The numbers are positions in Columns.
    private static WorkItem ReadItem(SqliteDataReader reader)
    {
        return new WorkItem
        {
            Sequence = reader.GetInt64(0),
            Id = reader.GetString(1),
            Queue = reader.GetString(2),
            Name = reader.GetString(3),
            Data = ParseJson(reader.GetString(4)),
            State = State(reader.GetString(5)),
            Priority = reader.GetInt32(6),
            MaxAttempts = reader.GetInt32(7),
            Backoff = reader.IsDBNull(8)
                ? null!
                : new WorkBackoff(Enum.Parse<WorkBackoffKind>(reader.GetString(8)),
                    TimeSpan.FromMilliseconds(reader.GetInt64(9))),
            FailedAttempts = reader.GetInt32(10),
            Starts = reader.GetInt32(11),
            Stalls = reader.GetInt32(12),
            Progress = reader.IsDBNull(13) ? null : ParseJson(reader.GetString(13)),
            Result = reader.IsDBNull(14) ? null : ParseJson(reader.GetString(14)),
            Error = Nullable(reader, 15)!,
            ErrorDetails = Nullable(reader, 16)!,
            Origin = new WorkOrigin(Enum.Parse<WorkOriginKind>(reader.GetString(17)), Nullable(reader, 18)!,
                Nullable(reader, 19)!),
            ParentId = Nullable(reader, 20)!,
            ScheduleId = Nullable(reader, 21)!,
            Worker = Nullable(reader, 22)!,
            CancelRequested = reader.GetInt64(23) != 0,
            AddedAt = Timestamp.Parse(reader.GetString(24)),
            RunAt = Time(reader, 25),
            StartedAt = Time(reader, 26),
            FinishedAt = Time(reader, 27)
        };
    }

    private static string? Nullable(SqliteDataReader reader, int column)
    {
        return reader.IsDBNull(column) ? null : reader.GetString(column);
    }

    private static DateTimeOffset? Time(SqliteDataReader reader, int column)
    {
        return reader.IsDBNull(column) ? null : Timestamp.Parse(reader.GetString(column));
    }

    private static string Text(WorkState state)
    {
        return state.ToString().ToLowerInvariant();
    }

    private static WorkState State(string text)
    {
        return Enum.Parse<WorkState>(text, ignoreCase: true);
    }

    private static string Json(JsonElement json)
    {
        return json.ValueKind == JsonValueKind.Undefined ? "null" : json.GetRawText();
    }

    private static JsonElement ParseJson(string text)
    {
        return JsonElement.Parse(text);
    }
}
