using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class PerlinNoise
{
    private const int N = 256;
    private readonly Vector3[] _ranVec = new Vector3[N];
    private readonly int[] _permX, _permY, _permZ;

    public PerlinNoise(Random rng)
    {
        for (int i = 0; i < N; i++)
            _ranVec[i] = Vector3.Normalize(new Vector3(
                -1f + 2f * (float)rng.NextDouble(),
                -1f + 2f * (float)rng.NextDouble(),
                -1f + 2f * (float)rng.NextDouble()));

        _permX = Perm(rng);
        _permY = Perm(rng);
        _permZ = Perm(rng);
    }

    public float Noise(Vector3 p)
    {
        float u = p.X - MathF.Floor(p.X);
        float v = p.Y - MathF.Floor(p.Y);
        float w = p.Z - MathF.Floor(p.Z);
        int i = (int)MathF.Floor(p.X);
        int j = (int)MathF.Floor(p.Y);
        int k = (int)MathF.Floor(p.Z);

        var c = new Vector3[2, 2, 2];
        for (int di = 0; di < 2; di++)
        for (int dj = 0; dj < 2; dj++)
        for (int dk = 0; dk < 2; dk++)
            c[di, dj, dk] = _ranVec[_permX[(i+di)&255] ^ _permY[(j+dj)&255] ^ _permZ[(k+dk)&255]];

        return TrilinearInterp(c, u, v, w);
    }

    public float Turbulence(Vector3 p, int depth = 7)
    {
        float accum = 0f, weight = 1f;
        for (int i = 0; i < depth; i++)
        {
            accum += weight * Noise(p);
            weight *= 0.5f;
            p = p * 2f;
        }
        return MathF.Abs(accum);
    }

    private static float TrilinearInterp(Vector3[,,] c, float u, float v, float w)
    {
        float uu = u*u*(3f - 2f*u), vv = v*v*(3f - 2f*v), ww = w*w*(3f - 2f*w);
        float accum = 0f;
        for (int i = 0; i < 2; i++)
        for (int j = 0; j < 2; j++)
        for (int k = 0; k < 2; k++)
        {
            var wv = new Vector3(u - i, v - j, w - k);
            accum += (i*uu + (1-i)*(1-uu)) * (j*vv + (1-j)*(1-vv)) * (k*ww + (1-k)*(1-ww))
                     * Vector3.Dot(c[i,j,k], wv);
        }
        return accum;
    }

    private static int[] Perm(Random rng)
    {
        var p = new int[N];
        for (int i = 0; i < N; i++) p[i] = i;
        for (int i = N-1; i > 0; i--)
        {
            int t = rng.Next(i+1);
            (p[i], p[t]) = (p[t], p[i]);
        }
        return p;
    }
}
