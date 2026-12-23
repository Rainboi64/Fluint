//
// BuildReport.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.Modularity;

/// <summary>One message of the compiler.</summary>
/// <param name="File">Relative to the module's folder, or empty when it is about the module as a whole.</param>
/// <param name="Line">Counted from 1. 0 when there is no line.</param>
/// <param name="Column">Counted from 1. 0 when there is no line.</param>
/// <param name="Code">The compiler's code, such as <c>CS0103</c>, or a <c>FLUINT...</c> code of the workshop.</param>
public sealed record BuildDiagnostic(bool IsError, string File, int Line, int Column, string Code, string Message)
{
    /// <summary>The usual form, which editors and terminals turn into a link.</summary>
    public override string ToString()
    {
        var place = File.Length == 0 ? "" : Line == 0 ? $"{File}: " : $"{File}({Line},{Column}): ";
        return $"{place}{(IsError ? "error" : "warning")} {Code}: {Message}";
    }
}

/// <summary>The outcome of a build.</summary>
/// <param name="Version">The stored version. Null when the build failed.</param>
public sealed record BuildReport(
    string Module,
    int? Version,
    IReadOnlyList<BuildDiagnostic> Diagnostics,
    TimeSpan Duration)
{
    public bool Succeeded => Version is not null;

    public override string ToString()
    {
        var headline = Succeeded
            ? $"{Module}: built version {Version} in {Duration.TotalMilliseconds:0} ms"
            : $"{Module}: the build failed";
        return string.Join("\n", Diagnostics.Select(diagnostic => "  " + diagnostic).Prepend(headline));
    }
}

/// <summary>One <see cref="ModuleTestAttribute" /> method that was run.</summary>
/// <param name="Error">Null when it passed.</param>
public sealed record ModuleTestResult(string Name, string? Error);

/// <summary>What happened when a version was tried in a separate process.</summary>
/// <param name="Problems">Everything that went wrong apart from failed tests: a load error, a crash, a timeout.</param>
public sealed record TrialReport(
    string Module,
    int Version,
    IReadOnlyList<ModuleTestResult> Tests,
    IReadOnlyList<string> Problems,
    TimeSpan Duration)
{
    public bool Passed => Problems.Count == 0 && Tests.All(test => test.Error is null);

    public override string ToString()
    {
        var lines = new List<string>
        {
            $"{Module} version {Version}: {(Passed ? "passed" : "FAILED")}, {Tests.Count} test(s), " +
            $"{Duration.TotalMilliseconds:0} ms"
        };
        lines.AddRange(Tests.Select(test => $"  {(test.Error is null ? "ok  " : "FAIL")} {test.Name} {test.Error}".TrimEnd()));
        lines.AddRange(Problems.Select(problem => $"  problem: {problem}"));
        return string.Join("\n", lines);
    }
}

/// <summary>Build, trial and swap in one. A step that was not reached is null.</summary>
public sealed record UpdateReport(BuildReport Build, TrialReport? Trial, SwapReport? Swap)
{
    public bool Succeeded => Swap?.Succeeded == true;

    public override string ToString()
    {
        return string.Join("\n", new object?[] { Build, Trial, Swap }.Where(step => step is not null));
    }
}
