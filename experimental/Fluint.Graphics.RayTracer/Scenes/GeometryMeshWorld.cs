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
        if (meshes.Count == 0)
        {
            Camera = FallbackCamera();
            return;
        }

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

        Camera = FitCamera(aabbMin, aabbMax);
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
        // Sky gradient: pale blue at horizon, white overhead
        float t = 0.5f * (Vector3.Normalize(ray.Direction).Y + 1f);
        return new Color4(
            1f - t * 0.3f,
            1f - t * 0.1f,
            1f,
            1f);
    }

    private static TracerCamera FallbackCamera() =>
        new(new Vector3(0f, 0f, 5f), Vector3.Zero, Vector3.UnitY, 60f, 1f, 0f, 5f);
}
