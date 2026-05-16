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

    private Thread? _thread;
    private volatile bool _running;
    private byte[]? _readyBuffer;

    public RayTracerRenderer(int width, int height, int samplesPerPixel, int maxDepth)
    {
        _width = width; _height = height; _spp = samplesPerPixel; _maxDepth = maxDepth;
    }

    public byte[]? ConsumeBuffer() => Interlocked.Exchange(ref _readyBuffer, null);

    public void Start(World world)
    {
        _running = true;
        _thread = new Thread(() => Loop(world)) { IsBackground = true, Name = "RayTracer" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(3000);
    }

    private void Loop(World world)
    {
        world.Start();

        var accum  = new float[_width * _height * 3]; // R,G,B sums per pixel
        int passes = 0;
        var tiles  = BuildTiles(16);

        while (_running)
        {
            bool dirty = world.Update(0f);
            if (dirty)
            {
                Array.Clear(accum, 0, accum.Length);
                passes = 0;
            }

            Parallel.ForEach(tiles,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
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
                            var color = Trace(world.Camera.GetRay(u, v), world, _maxDepth);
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
