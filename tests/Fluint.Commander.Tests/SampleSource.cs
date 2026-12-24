//
// SampleSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Finding;

namespace Fluint.Commander.Tests;

public sealed class StageSource : IFindSource
{
    private static readonly IReadOnlyList<string> Stages = ["Harbour", "Lighthouse", "Old mill"];

    public string Id => "game.stages";

    public string Title => "Stages";

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        return Search;
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        return Task.FromResult(new FoundOutcome($"{found.Title} begins."));
    }

    private static IReadOnlyList<Found> Search(FindRequest request)
    {
        return request.Best(Stages, stage => stage, stage => (stage, null),
            (stage, match) => new Found(stage, stage, match.Score) { Marked = match.Marked });
    }
}
