using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Physics;

public static class Schwarzschild
{
    public enum GeodesicResult { Absorbed, Escaped, DiskHit }

    public static GeodesicResult Integrate(
        Vector3 origin,
        Vector3 direction,
        float rs,
        float influenceRadius,
        float diskInner,
        float diskOuter,
        out Vector3 exitDirection,
        out Vector3 diskHitPoint)
    {
        exitDirection = direction;
        diskHitPoint = new Vector3(0f, 0f, 0f);

        var pos = origin;
        var vel = direction;
        float prevY = pos.Y;
        const int maxSteps = 1000;

        for (int i = 0; i < maxSteps; i++)
        {
            float r2 = pos.X * pos.X + pos.Y * pos.Y + pos.Z * pos.Z;
            float r  = MathF.Sqrt(r2);

            if (r > influenceRadius)
            {
                exitDirection = vel;
                return GeodesicResult.Escaped;
            }

            if (r < rs * 0.5f)
                return GeodesicResult.Absorbed;

            // Adaptive step: smaller near the singularity
            float h = 0.1f * MathF.Max(r / influenceRadius, 0.005f);

            // Disk crossing check (between previous step end and current position)
            float currY = pos.Y;
            if (i > 0 && prevY * currY < 0f)
            {
                float tCross = prevY / (prevY - currY);
                // Linearly interpolate back to the crossing point
                var crossPos = new Vector3(
                    pos.X + vel.X * h * (tCross - 1f),
                    0f,
                    pos.Z + vel.Z * h * (tCross - 1f));
                float rDisk = MathF.Sqrt(crossPos.X * crossPos.X + crossPos.Z * crossPos.Z);
                if (rDisk >= diskInner && rDisk <= diskOuter)
                {
                    diskHitPoint = crossPos;
                    return GeodesicResult.DiskHit;
                }
            }

            RK4Step(ref pos, ref vel, h, rs);
            prevY = currY;
        }

        exitDirection = vel;
        return GeodesicResult.Escaped;
    }

    private static void RK4Step(ref Vector3 pos, ref Vector3 vel, float h, float rs)
    {
        var (k1p, k1v) = Deriv(pos, vel, rs);
        var (k2p, k2v) = Deriv(
            new Vector3(pos.X + 0.5f*h*k1p.X, pos.Y + 0.5f*h*k1p.Y, pos.Z + 0.5f*h*k1p.Z),
            new Vector3(vel.X + 0.5f*h*k1v.X, vel.Y + 0.5f*h*k1v.Y, vel.Z + 0.5f*h*k1v.Z),
            rs);
        var (k3p, k3v) = Deriv(
            new Vector3(pos.X + 0.5f*h*k2p.X, pos.Y + 0.5f*h*k2p.Y, pos.Z + 0.5f*h*k2p.Z),
            new Vector3(vel.X + 0.5f*h*k2v.X, vel.Y + 0.5f*h*k2v.Y, vel.Z + 0.5f*h*k2v.Z),
            rs);
        var (k4p, k4v) = Deriv(
            new Vector3(pos.X + h*k3p.X, pos.Y + h*k3p.Y, pos.Z + h*k3p.Z),
            new Vector3(vel.X + h*k3v.X, vel.Y + h*k3v.Y, vel.Z + h*k3v.Z),
            rs);

        float inv6 = h / 6f;
        pos = new Vector3(
            pos.X + inv6 * (k1p.X + 2f*k2p.X + 2f*k3p.X + k4p.X),
            pos.Y + inv6 * (k1p.Y + 2f*k2p.Y + 2f*k3p.Y + k4p.Y),
            pos.Z + inv6 * (k1p.Z + 2f*k2p.Z + 2f*k3p.Z + k4p.Z));
        vel = new Vector3(
            vel.X + inv6 * (k1v.X + 2f*k2v.X + 2f*k3v.X + k4v.X),
            vel.Y + inv6 * (k1v.Y + 2f*k2v.Y + 2f*k3v.Y + k4v.Y),
            vel.Z + inv6 * (k1v.Z + 2f*k2v.Z + 2f*k3v.Z + k4v.Z));
    }

    private static (Vector3 dPos, Vector3 dVel) Deriv(Vector3 pos, Vector3 vel, float rs)
    {
        float r2 = pos.X * pos.X + pos.Y * pos.Y + pos.Z * pos.Z;
        float r  = MathF.Sqrt(r2);
        float r5 = r2 * r2 * r;
        float k  = -1.5f * rs * rs / r5;
        return (vel, new Vector3(pos.X * k, pos.Y * k, pos.Z * k));
    }
}
