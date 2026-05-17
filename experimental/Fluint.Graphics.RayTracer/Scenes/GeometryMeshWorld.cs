using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Geometry;
using Fluint.Graphics.RayTracer.Materials;
using Fluint.Graphics.RayTracer.Objects;

namespace Fluint.Graphics.RayTracer.Scenes;

public class GeometryMeshWorld : World
{
    private readonly IGeometrySystem _geometry;
    private readonly Dictionary<IGeometryMesh, int> _versions = new();

    public List<BlackHoleParams> BlackHoles { get; } = new();

    public GeometryMeshWorld(IGeometrySystem geometry)
    {
        _geometry = geometry;
    }

    public override void Start() => Rebuild();

    public override bool Update(float deltaTime)
    {
        var meshes = _geometry.Meshes;
        bool dirty = meshes.Count != _versions.Count
            || meshes.Any(m => !_versions.TryGetValue(m, out int v) || v != m.Version);

        if (dirty) Rebuild();
        return dirty;
    }

    public void Rebuild()
    {
        Objects.Clear();

        var meshes = _geometry.Meshes;
        var aabbMin = new Vector3(float.MaxValue);
        var aabbMax = new Vector3(float.MinValue);

        foreach (var mesh in meshes)
        {
            _versions[mesh] = mesh.Version;

            var color = new Color4(mesh.BaseColor.X, mesh.BaseColor.Y, mesh.BaseColor.Z, 1f);
            if (color.Red == 0f && color.Green == 0f && color.Blue == 0f)
                color = new Color4(0.8f, 0.8f, 0.8f, 1f);

            var material = new Lambertian(new SolidColor(color));

            foreach (var face in mesh.Faces)
            {
                var verts = mesh.GetFaceVertices(face).ToArray();
                for (int i = 1; i < verts.Length - 1; i++)
                {
                    var v0 = verts[0].Position;
                    var v1 = verts[i].Position;
                    var v2 = verts[i + 1].Position;

                    Objects.Add(new Triangle(v0, v1, v2, material));

                    ExpandAABB(ref aabbMin, ref aabbMax, v0);
                    ExpandAABB(ref aabbMin, ref aabbMax, v1);
                    ExpandAABB(ref aabbMin, ref aabbMax, v2);
                }
            }
        }

        var geometryScene = new HittableList();
        if (Objects.Count > 0)
        {
            var bvh = new BVHNode(Objects, 0f, 1f);
            Objects.Clear();
            Objects.Add(bvh);
            geometryScene.Add(bvh);
        }

        foreach (var bhp in BlackHoles)
            Objects.Add(new BlackHole(bhp, geometryScene));

        Camera = ChooseCamera(meshes.Count > 0, aabbMin, aabbMax);
    }

    private TracerCamera ChooseCamera(bool hasGeometry, Vector3 aabbMin, Vector3 aabbMax)
    {
        if (BlackHoles.Count > 0)
        {
            // Position camera outside the influence radius, slightly elevated and offset
            // so the shadow, lensing ring, and Doppler-asymmetric disk are all visible.
            var bh = BlackHoles[0];
            float dist = bh.InfluenceRadius * 3f;
            var lookFrom = bh.Position + new Vector3(dist * 0.15f, dist * 0.25f, dist);
            return new TracerCamera(lookFrom, bh.Position, Vector3.UnitY, 40f, 1f, 0f, dist);
        }

        return hasGeometry ? FitCamera(aabbMin, aabbMax) : FallbackCamera();
    }

    private static void ExpandAABB(ref Vector3 min, ref Vector3 max, Vector3 p)
    {
        min = new Vector3(MathF.Min(min.X, p.X), MathF.Min(min.Y, p.Y), MathF.Min(min.Z, p.Z));
        max = new Vector3(MathF.Max(max.X, p.X), MathF.Max(max.Y, p.Y), MathF.Max(max.Z, p.Z));
    }

    private static TracerCamera FitCamera(Vector3 min, Vector3 max)
    {
        var center = (min + max) * 0.5f;
        var extent = max - min;
        float dist = MathF.Max(MathF.Max(extent.X, extent.Y), extent.Z) * 2.5f;
        var lookFrom = center + new Vector3(0f, 0f, dist);
        return new TracerCamera(lookFrom, center, Vector3.UnitY, 60f, 1f, 0f, dist);
    }

    public override Color4 Background(TracerRay ray)
    {
        var dir = Vector3.Normalize(ray.Direction);

        // Deep space: near-black with a faint blue-violet tint
        const float ambient = 0.012f;
        float nebula = ambient + 0.006f * MathF.Max(0f, -dir.Y);
        float r = nebula * 0.35f;
        float g = nebula * 0.40f;
        float b = nebula;

        float star = StarBrightness(dir);
        return new Color4(r + star, g + star, b + star * 0.88f, 1f);
    }

    // Procedural starfield: hash sphere cells, place a star in ~0.2% of them.
    private static float StarBrightness(Vector3 dir)
    {
        const int N = 512;
        float u = (MathF.Atan2(dir.Z, dir.X) / (2f * MathF.PI) + 1f) % 1f;
        float sinY = MathF.Max(-1f, MathF.Min(1f, dir.Y));
        float v = MathF.Asin(sinY) / MathF.PI + 0.5f;

        int cu = (int)(u * N) % N;
        int cv = MathF.Max(0f, MathF.Min(N - 1f, v * N)) is var cvf ? (int)cvf : 0;

        uint h = WangHash((uint)(cu * 1_000_003 + cv));
        if ((h & 0x1FF) != 0) return 0f;   // ~1 in 512 cells has a star

        float brightness = 0.3f + 0.7f * ((h >> 9 & 0xFF) / 255f);
        float fu = u * N - cu;
        float fv = v * N - cv;
        float sx = (h >> 17 & 0xFF) / 255f;
        float sy = (h >> 25 & 0x7F) / 127f;
        float d2 = (fu - sx) * (fu - sx) + (fv - sy) * (fv - sy);
        return brightness * MathF.Exp(-d2 * 500f);
    }

    private static uint WangHash(uint s)
    {
        s = (s ^ 61u) ^ (s >> 16);
        s *= 9u;
        s ^= s >> 4;
        s *= 0x27d4eb2du;
        s ^= s >> 15;
        return s;
    }

    private static TracerCamera FallbackCamera() =>
        new(new Vector3(0f, 0f, 5f), Vector3.Zero, Vector3.UnitY, 60f, 1f, 0f, 5f);
}
