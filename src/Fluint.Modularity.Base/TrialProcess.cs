//
// TrialProcess.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Fluint.Layer.Runtime;

namespace Fluint.Modularity.Base;

/// <summary>Starts the console host with <c>--trial</c> and reads what it reports.</summary>
internal static class TrialProcess
{
    private const string Host = "Fluint.SDK";
    private const int KeptLines = 500;

    /// <param name="versions">The candidate first, then the other swapped modules the live process runs.</param>
    public static TrialReport Run(string sourceFolder, IReadOnlyList<KeyValuePair<string, int>> versions,
        IReadOnlyCollection<string> disabledAssemblies, TimeSpan timeout, CancellationToken cancellation)
    {
        var (module, version) = versions[0];
        var started = Stopwatch.GetTimestamp();
        var start = FindHost();
        start.ArgumentList.Add(HotSwapOptions.HotSwapArgument);
        start.ArgumentList.Add(sourceFolder);
        start.ArgumentList.Add(HotSwapOptions.TrialArgument);
        start.ArgumentList.Add(string.Join(',', versions.Select(entry => $"{entry.Key}@{entry.Value}")));

        if (disabledAssemblies.Count > 0)
        {
            start.ArgumentList.Add("--disable-module");
            start.ArgumentList.Add(string.Join(',', disabledAssemblies));
        }

        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;

        // Only the end is kept: a module that prints in an endless loop must not fill the memory of this process.
        var lines = new Queue<string>();

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, line) => Keep(line.Data);
        process.ErrorDataReceived += (_, line) => Keep(line.Data);
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(timeout);

        try
        {
            process.WaitForExitAsync(limit.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            cancellation.ThrowIfCancellationRequested();
            return Report([], [$"It did not finish within {timeout.TotalSeconds:0} seconds and was stopped."]);
        }

        string output;

        lock (lines)
        {
            output = string.Join('\n', lines);
        }

        return ModuleTrial.ReadResult(output) is { } result
            ? Report(result.Tests, result.Problems)
            : Report([],
            [
                $"The process ended with code {process.ExitCode} before it was done. Its last output: " +
                string.Join(" | ", output.Split('\n').Where(line => line.Length > 0).TakeLast(15))
            ]);

        void Keep(string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (lines)
            {
                lines.Enqueue(line);

                if (lines.Count > KeptLines)
                {
                    lines.Dequeue();
                }
            }
        }

        TrialReport Report(IReadOnlyList<ModuleTestResult> tests, IReadOnlyList<string> problems)
        {
            return new TrialReport(module, version, tests, problems, Stopwatch.GetElapsedTime(started));
        }
    }

    /// <summary>The console host, started the same way as this process: through <c>dotnet</c> or as an executable.</summary>
    private static ProcessStartInfo FindHost()
    {
        var library = Path.Combine(AppContext.BaseDirectory, Host + ".dll");
        var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? Host + ".exe" : Host);
        var self = Environment.ProcessPath;

        if (File.Exists(library) && Path.GetFileNameWithoutExtension(self) == "dotnet")
        {
            return new ProcessStartInfo(self!, [library]);
        }

        return File.Exists(executable)
            ? new ProcessStartInfo(executable)
            : throw new ModuleException(
                $"New module versions are tried in a separate process, and its program \"{executable}\" is missing.");
    }
}
