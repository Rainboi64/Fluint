using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Rendering;

public class RayTracerRenderer
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _spp;
    private readonly int _maxDepth;

    // Set once the first scene has arrived; the tracer thread sleeps on it until then.
    private readonly ManualResetEventSlim _sceneAvailable = new(false);

    private Thread? _thread;
    private CancellationTokenSource? _stopping;
    private byte[]? _readyBuffer;

    // The mailbox between the threads: SetScene puts a world in, the tracer thread takes it out at the
    // start of its next pass. A reference is written and read in one step, so the tracer sees either the
    // old world or the new one, never half of each.
    private World? _submitted;
    private Exception? _failure;

    // The world being traced, already built. Only the tracer thread touches it.
    private World? _current;

    public RayTracerRenderer(int width, int height, int samplesPerPixel, int maxDepth)
    {
        _width = width; _height = height; _spp = samplesPerPixel; _maxDepth = maxDepth;
    }

    public bool IsRunning => _thread is { IsAlive: true };

    /// <summary>
    ///     The exception that ended the tracer thread, if one did.
    /// </summary>
    public Exception? Failure => Volatile.Read(ref _failure);

    public byte[]? ConsumeBuffer() => Interlocked.Exchange(ref _readyBuffer, null);

    /// <summary>
    ///     Hands a world over to the tracer. From this call on the caller must not touch it again. The pass
    ///     that is running finishes with the previous world; the next one starts from scratch with this one.
    /// </summary>
    public void SetScene(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        Volatile.Write(ref _submitted, world);
        _sceneAvailable.Set();
    }

    public void Start()
    {
        if (IsRunning) return;

        _stopping?.Dispose();

        var stopping = new CancellationTokenSource();
        _stopping = stopping;
        Volatile.Write(ref _failure, null);

        _thread = new Thread(() => Run(stopping.Token)) { IsBackground = true, Name = "RayTracer" };
        _thread.Start();
    }

    /// <summary>
    ///     Stops tracing and waits for the thread to end. The scene is kept, so <see cref="Start" /> resumes
    ///     with it.
    /// </summary>
    public void Stop()
    {
        var thread = _thread;
        if (thread is null) return;

        _stopping!.Cancel();

        // The tracer checks for cancellation between tiles, so this normally takes milliseconds. The limit
        // keeps a stuck ray from freezing the caller, which is the main thread.
        if (thread.Join(TimeSpan.FromSeconds(5)))
            _thread = null;
    }

    private void Run(CancellationToken stopping)
    {
        try
        {
            Loop(stopping);
        }
        catch (OperationCanceledException)
        {
            // Stop() was called.
        }
        catch (Exception e)
        {
            // An exception that leaves a thread's entry method ends the process. Keep it for the panel.
            Volatile.Write(ref _failure, e);
        }
    }

    private void Loop(CancellationToken stopping)
    {
        var accum  = new float[_width * _height * 3]; // R,G,B sums per pixel
        int passes = 0;
        var tiles  = BuildTiles(16);

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1),
            // Checked between tiles, so Stop() does not have to wait for a whole pass.
            CancellationToken = stopping
        };

        while (!stopping.IsCancellationRequested)
        {
            var submitted = Volatile.Read(ref _submitted);

            if (submitted is null)
            {
                _sceneAvailable.Wait(stopping);
                continue;
            }

            if (!ReferenceEquals(submitted, _current))
            {
                // Built here, on this thread, from data nobody else can reach any more.
                submitted.Start();
                _current = submitted;

                Array.Clear(accum, 0, accum.Length);
                passes = 0;
            }

            // The whole pass reads this one local: a scene set meanwhile waits for the next pass.
            var scene = _current;

            Parallel.ForEach(tiles, options,
                tile =>
                {
                    int ex = Math.Min(tile.x + tile.w, _width);
                    int ey = Math.Min(tile.y + tile.h, _height);
                    for (int y = tile.y; y < ey; y++)
                    for (int x = tile.x; x < ex; x++)
                    {
                        for (int s = 0; s < _spp; s++)
                        {
                            float u = (x + RayMath.RandomFloat()) / (_width  - 1);
                            float v = (y + RayMath.RandomFloat()) / (_height - 1);
                            var color = Trace(scene.Camera.GetRay(u, v), scene, _maxDepth);
                            // flip Y: ray tracer origin is bottom-left, texture origin is top-left
                            int idx = ((_height - 1 - y) * _width + x) * 3;
                            accum[idx]     += color.Red;
                            accum[idx + 1] += color.Green;
                            accum[idx + 2] += color.Blue;
                        }
                    }
                });

            passes++;
            Interlocked.Exchange(ref _readyBuffer, ToRgba8(accum, passes * _spp));
        }
    }

    private static Color4 Trace(TracerRay ray, World world, int depth)
    {
        if (depth <= 0) return Color4.Black;

        if (!world.Hit(ray, 0.001f, float.MaxValue, out var rec))
            return world.Background(ray);

        var emitted = rec!.Material!.Emitted(rec.U, rec.V, rec.Point);

        if (!rec.Material.Scatter(ray, rec, out var atten, out var scattered))
            return emitted;

        var bounced = Trace(scattered, world, depth - 1);
        return new Color4(
            emitted.Red   + atten.Red   * bounced.Red,
            emitted.Green + atten.Green * bounced.Green,
            emitted.Blue  + atten.Blue  * bounced.Blue,
            1f);
    }

    private byte[] ToRgba8(float[] accum, int totalSamples)
    {
        var buf = new byte[_width * _height * 4];
        float inv = 1f / totalSamples;
        for (int i = 0; i < _width * _height; i++)
        {
            buf[i*4+0] = RayMath.GammaToByte(accum[i*3+0] * inv);
            buf[i*4+1] = RayMath.GammaToByte(accum[i*3+1] * inv);
            buf[i*4+2] = RayMath.GammaToByte(accum[i*3+2] * inv);
            buf[i*4+3] = 255;
        }
        return buf;
    }

    private List<(int x, int y, int w, int h)> BuildTiles(int size)
    {
        var tiles = new List<(int, int, int, int)>();
        for (int y = 0; y < _height; y += size)
        for (int x = 0; x < _width;  x += size)
            tiles.Add((x, y, size, size));
        return tiles;
    }
}
