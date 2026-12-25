//
// Connection.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Networking;

namespace Fluint.Multiplayer;

/// <summary>Moves messages between a <see cref="Line" /> and the other program, away from the main thread.</summary>
internal static class Connection
{
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(Limits.SilentSeconds);

    /// <summary>Runs until the connection is over. Never throws: the reason is in <see cref="Line.EndReason" />.</summary>
    /// <param name="connection">Is disposed at the end.</param>
    /// <param name="line">The queues.</param>
    /// <param name="longest">The longest message to accept.</param>
    /// <param name="isGuest">Whether the other side is a guest, who may not send as fast as they like.</param>
    /// <param name="wake">Called when something has arrived.</param>
    /// <param name="cancellation">Ends it at once.</param>
    public static async Task RunAsync(INetworkConnection connection, Line line, int longest, bool isGuest, Action wake, CancellationToken cancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var reading = ReadAsync(connection, line, longest, isGuest, wake, stop.Token);
        var writing = WriteAsync(connection, line, stop.Token);
        await Task.WhenAny(reading, writing).ConfigureAwait(false);

        // Something may have arrived just before the end, such as the reason for it.
        if (writing.IsCompleted && !reading.IsCompleted)
        {
            await Task.WhenAny(reading, Task.Delay(500, CancellationToken.None)).ConfigureAwait(false);
        }

        await stop.CancelAsync().ConfigureAwait(false);
        connection.Dispose();
        await Task.WhenAll(reading, writing).ConfigureAwait(false);
        line.End("The connection was closed.");
        wake();
    }

    private static async Task ReadAsync(INetworkConnection connection, Line line, int longest, bool isGuest, Action wake, CancellationToken cancellation)
    {
        var allowance = new Allowance();
        try
        {
            while (true)
            {
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                patience.CancelAfter(Silence);
                byte[]? bytes;
                try
                {
                    bytes = await connection.ReceiveAsync(longest, patience.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    line.End("The other program has not answered for a while.");
                    return;
                }

                if (bytes == null)
                {
                    line.End("The other program is gone.");
                    return;
                }

                line.Receive(bytes);
                wake();
                if (isGuest)
                {
                    await Task.Delay(allowance.Use(bytes.Length), cancellation).ConfigureAwait(false);
                }

                // Not reading makes the other side wait too. That is the point.
                while (!line.HasRoom)
                {
                    await Task.Delay(5, cancellation).ConfigureAwait(false);
                }
            }
        }
        catch (InvalidDataException exception)
        {
            line.End($"They sent something that makes no sense: {exception.Message}");
        }
        catch (Exception)
        {
            line.End("The connection was lost.");
        }
    }

    private static async Task WriteAsync(INetworkConnection connection, Line line, CancellationToken cancellation)
    {
        try
        {
            var ping = new Ping().ToBytes();
            var idle = Stopwatch.StartNew();
            while (await line.WaitAsync(TimeSpan.FromSeconds(Limits.PingSeconds + 0.1), cancellation).ConfigureAwait(false))
            {
                while (line.TryTake(out var bytes))
                {
                    await SendAsync(bytes).ConfigureAwait(false);
                    idle.Restart();
                }

                if (idle.Elapsed.TotalSeconds >= Limits.PingSeconds && !line.IsEnded)
                {
                    await SendAsync(ping).ConfigureAwait(false);
                    idle.Restart();
                }
            }
        }
        catch (Exception)
        {
            line.End("The connection was lost.");
        }

        async Task SendAsync(byte[] bytes)
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            patience.CancelAfter(Silence);
            await connection.SendAsync(bytes, patience.Token).ConfigureAwait(false);
        }
    }

    /// <summary>How long to wait so that somebody stays below the allowed speed. Short bursts are free.</summary>
    /// <param name="clock">Another one than that of the computer, for tests.</param>
    internal sealed class Allowance(TimeProvider? clock = null)
    {
        private readonly TimeProvider _clock = clock ?? TimeProvider.System;
        private readonly long _start = (clock ?? TimeProvider.System).GetTimestamp();
        private double _used;
        private double _last;

        public TimeSpan Use(int bytes)
        {
            var now = _clock.GetElapsedTime(_start).TotalSeconds;
            _used = Math.Max(0, _used - (now - _last)) + Math.Max(1.0 / Limits.MessagesPerSecond, (double)bytes / Limits.BytesPerSecond);
            _last = now;
            return _used > 1 ? TimeSpan.FromSeconds(_used - 1) : TimeSpan.Zero;
        }
    }
}
