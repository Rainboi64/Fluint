//
// Patient.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

global using Fluint.Tests;
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit.Sdk;

namespace Fluint.Tests;

/// <summary>
///     Waits until something happens. It looks often, so a test is not longer than what it waits for, and gives up late, so
///     that a busy computer is no reason to fail. Every test project has this file, see <c>Directory.Build.props</c>.
/// </summary>
internal static class Patient
{
    /// <summary>Longer than anything takes when all cores are busy. Only what never happens needs it.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    /// <param name="isSo">Is asked again and again, on this thread.</param>
    /// <param name="between">What has to go on meanwhile, for example a frame.</param>
    /// <param name="now">Says how things are, for the message when it did not happen.</param>
    /// <param name="what">What was waited for. The condition itself, unless something else is given.</param>
    public static void Until(Func<bool> isSo, Action? between = null, Func<string?>? now = null, [CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        for (var clock = Stopwatch.StartNew(); !isSo(); Thread.Sleep(1))
        {
            Check(clock, now, what);
            between?.Invoke();
        }
    }

    /// <inheritdoc cref="Until" />
    public static async Task UntilAsync(Func<bool> isSo, Func<string?>? now = null, [CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        for (var clock = Stopwatch.StartNew(); !isSo();)
        {
            Check(clock, now, what);
            if (clock.ElapsedMilliseconds < 5)
            {
                await Task.Yield();
            }
            else
            {
                await Task.Delay(1);
            }
        }
    }

    private static void Check(Stopwatch clock, Func<string?>? now, string what)
    {
        if (clock.Elapsed > Limit)
        {
            throw new XunitException($"This did not happen in {Limit.TotalMinutes} minutes: {what}{(now == null ? "" : $"\nNow: {now()}")}");
        }
    }
}
