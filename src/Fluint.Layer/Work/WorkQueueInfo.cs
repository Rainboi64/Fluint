//
// WorkQueueInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.Work;

/// <summary>
///     One queue as a panel shows it.
/// </summary>
/// <param name="Counts">How many jobs are in each state. A state with none is not listed.</param>
/// <param name="MissingHandlers">
///     Names of jobs that wait to run and that no loaded module handles. They are not lost; they start when a
///     handler appears.
/// </param>
public sealed record WorkQueueInfo(
    string Name,
    WorkQueueOptions Options,
    bool Paused,
    IReadOnlyDictionary<WorkState, int> Counts,
    IReadOnlyList<string> MissingHandlers)
{
    public int Count(WorkState state)
    {
        return Counts.GetValueOrDefault(state);
    }

    public int Total => Counts.Values.Sum();
}

/// <summary>
///     Which jobs to list, and which page of them. Everything left out matches everything.
/// </summary>
public sealed record WorkQuery
{
    public const int MaxLimit = 1000;

    public string Queue { get; init; }

    public string Name { get; init; }

    public IReadOnlyCollection<WorkState> States { get; init; } = [];

    public WorkOriginKind? OriginKind { get; init; }

    public string SessionId { get; init; }

    public string ParentId { get; init; }

    public int Offset { get; init; }

    /// <summary>At most <see cref="MaxLimit" />.</summary>
    public int Limit { get; init; } = 50;

    /// <summary>Newest first is what a person browsing wants.</summary>
    public bool OldestFirst { get; init; }
}

/// <param name="Total">How many jobs match in all, not only on this page.</param>
public sealed record WorkPage(IReadOnlyList<WorkItem> Items, int Total);
