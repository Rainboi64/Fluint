using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Core;

public class Canvas
{
    private readonly Color4[] _accum;
    private readonly int[] _counts;

    public int Width { get; }
    public int Height { get; }

    public Canvas(int width, int height)
    {
        Width = width;
        Height = height;
        _accum = new Color4[width * height];
        _counts = new int[width * height];
    }

    // Not thread-safe — call from a single thread only; the renderer uses local arrays for parallel work
    public void AddSample(int x, int y, Color4 color)
    {
        int i = y * Width + x;
        _accum[i].Red += color.Red;
        _accum[i].Green += color.Green;
        _accum[i].Blue += color.Blue;
        _counts[i]++;
    }

    public Color4[] GetAveraged()
    {
        var result = new Color4[_accum.Length];
        for (int i = 0; i < _accum.Length; i++)
        {
            int n = Math.Max(1, _counts[i]);
            result[i] = new Color4(_accum[i].Red / n, _accum[i].Green / n, _accum[i].Blue / n, 1f);
        }
        return result;
    }

    public void Clear()
    {
        Array.Clear(_accum, 0, _accum.Length);
        Array.Clear(_counts, 0, _counts.Length);
    }
}
