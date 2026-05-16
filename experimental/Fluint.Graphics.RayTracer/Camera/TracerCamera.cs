using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Camera;

public class TracerCamera
{
    private readonly Vector3 _origin;
    private readonly Vector3 _llCorner;
    private readonly Vector3 _horizontal;
    private readonly Vector3 _vertical;
    private readonly Vector3 _u, _v;
    private readonly float _lensRadius;
    private readonly float _t0, _t1;

    public TracerCamera(
        Vector3 lookFrom, Vector3 lookAt, Vector3 vUp,
        float vFovDeg, float aspectRatio,
        float aperture = 0f, float focusDist = 1f,
        float time0 = 0f, float time1 = 0f)
    {
        float theta = vFovDeg * MathF.PI / 180f;
        float h = MathF.Tan(theta / 2f);
        float vpH = 2f * h;
        float vpW = aspectRatio * vpH;

        var w = Vector3.Normalize(lookFrom - lookAt);
        _u = Vector3.Normalize(Vector3.Cross(vUp, w));
        _v = Vector3.Cross(w, _u);

        _origin     = lookFrom;
        _horizontal = focusDist * vpW * _u;
        _vertical   = focusDist * vpH * _v;
        _llCorner   = _origin - _horizontal / 2f - _vertical / 2f - focusDist * w;
        _lensRadius = aperture / 2f;
        _t0 = time0; _t1 = time1;
    }

    public TracerRay GetRay(float s, float t)
    {
        var rd = _lensRadius * RayMath.RandomInUnitDisk();
        var offset = _u * rd.X + _v * rd.Y;
        float time = _t0 + RayMath.RandomFloat() * (_t1 - _t0);
        return new TracerRay(
            _origin + offset,
            _llCorner + s * _horizontal + t * _vertical - _origin - offset,
            time);
    }
}
