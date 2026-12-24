//
// Prices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Chat.Claude;

/// <summary>What a model costs, in dollars for a million tokens.</summary>
/// <remarks>From https://platform.claude.com/docs/en/about-claude/pricing, read on 2026-12-24. The API reports tokens, not money.</remarks>
internal sealed record Prices(string Model, decimal Input, decimal CacheWrite, decimal CacheRead, decimal Output)
{
    /// <summary>The first one is used when the person chose none.</summary>
    public static IReadOnlyList<Prices> All
    {
        get;
    } =
    [
        new("claude-opus-5-6", 4m, 5m, 0.20m, 20m),
        new("claude-sonnet-5-6", 2m, 2.50m, 0.10m, 10m),
        new("claude-haiku-5-5", 0.10m, 0.125m, 0.01m, 0.50m) { LongPrompt = 100_000, LongFactor = 5 },
        new("claude-fable-5-2", 8m, 10m, 0.20m, 40m)
    ];

    /// <summary>A longer prompt than this many tokens makes the whole request dearer.</summary>
    public long LongPrompt
    {
        get;
        private init;
    } = long.MaxValue;

    public decimal LongFactor
    {
        get;
        private init;
    } = 1;

    public static Prices? Of(string model)
    {
        return model.Length == 0 ? All[0] : All.FirstOrDefault(prices => prices.Model.Equals(model, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What one request costs. The four kinds of tokens do not overlap.</summary>
    public decimal Cost(long input, long cacheWrite, long cacheRead, long output)
    {
        var factor = input + cacheWrite + cacheRead > LongPrompt ? LongFactor : 1;
        return factor * ((input * Input) + (cacheWrite * CacheWrite) + (cacheRead * CacheRead) + (output * Output)) / 1_000_000;
    }
}
