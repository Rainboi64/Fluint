//
// Measured.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Xunit;

namespace Fluint.Tests;

/// <summary>
///     How much work something is. How long it takes depends on what else the computer does, so a normal test run counts
///     instead, and never fails for a time. Times are checked when they are asked for, with the computer to itself:
///     <c>FLUINT_FLOW_SPEED=1 fluint-queue --alone dotnet test tests/Fluint.Flows.Tests -c Release</c>.
/// </summary>
internal static class Measured
{
    public static bool IsAsked => Environment.GetEnvironmentVariable("FLUINT_FLOW_SPEED") == "1";

    /// <summary>What this thread asked the memory for. The same on every computer, but for a little that .NET needs itself.</summary>
    public static long Bytes(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>Fails for a time only when times are asked for.</summary>
    public static void Under(double most, double milliseconds, string what)
    {
        Assert.True(!IsAsked || milliseconds < most, $"{what}: {milliseconds:0.0} ms, and it should be less than {most} ms.");
    }
}
