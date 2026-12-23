//
// SourceWatcher.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Fluint.Modularity.Base;

/// <summary>Calls back once the files of a module were changed and have been quiet for a moment.</summary>
internal sealed class SourceWatcher : IDisposable
{
    // One "save" is several file events, and a tool may save several files. Wait until it is over.
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    private readonly SemaphoreSlim _changed = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly FileSystemWatcher _watcher;

    public SourceWatcher(string folder, Action<CancellationToken> onChanged)
    {
        _watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true };
        _watcher.Changed += OnEvent;
        _watcher.Created += OnEvent;
        _watcher.Deleted += OnEvent;
        _watcher.Renamed += OnEvent;
        _watcher.EnableRaisingEvents = true;
        _ = Task.Run(() => RunAsync(onChanged));
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _stop.Cancel();
    }

    private void OnEvent(object sender, FileSystemEventArgs change)
    {
        // Not bin and obj, which an editor writes to while the user is typing.
        if (Path.GetExtension(change.Name)?.ToLowerInvariant() is ".cs" or ".csproj" or ".dll"
            && !change.Name!.Replace('\\', '/').StartsWith("obj/", StringComparison.Ordinal)
            && !change.Name!.Replace('\\', '/').StartsWith("bin/", StringComparison.Ordinal))
        {
            _changed.Release();
        }
    }

    private async Task RunAsync(Action<CancellationToken> onChanged)
    {
        try
        {
            while (true)
            {
                await _changed.WaitAsync(_stop.Token);

                while (await _changed.WaitAsync(Quiet, _stop.Token))
                {
                    // Another event within the quiet time: keep waiting.
                }

                onChanged(_stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
    }
}
