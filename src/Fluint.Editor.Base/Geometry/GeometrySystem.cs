using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Geometry;

public class GeometrySystem : IGeometrySystem
{
    private readonly List<IGeometryMesh> _meshes = new();
    private readonly Dictionary<string, IGeometryOperation> _operations = new();

    public IReadOnlyCollection<IGeometryMesh> Meshes => _meshes;
    public SelectionMode SelectionMode { get; set; } = SelectionMode.Vertex;
    public bool RenderSurfaces  { get; set; } = true;
    public bool RenderWireframe { get; set; } = true;

    public void Register(IGeometryMesh component) => _meshes.Add(component);
    public void Purge(IGeometryMesh component) => _meshes.Remove(component);

    public bool Pick(Ray ray, out IVertex vertex)
    {
        const float threshold = 0.15f;
        foreach (var mesh in _meshes)
        {
            foreach (var v in mesh.Vertices)
            {
                var toPoint = v.Position - ray.Position;
                var proj = MathF.Max(0f, Vector3.Dot(toPoint, ray.Direction));
                var closest = ray.Position + ray.Direction * proj;
                if ((v.Position - closest).Length() < threshold)
                {
                    vertex = v;
                    return true;
                }
            }
        }
        vertex = null;
        return false;
    }

    public bool Pick(Ray ray, out IEdge edge)
    {
        const float threshold = 0.1f;
        foreach (var mesh in _meshes)
        {
            foreach (var e in mesh.Edges)
            {
                var a = e.HalfEdge.Origin.Position;
                var b = e.HalfEdge.Twin?.Origin.Position ?? a;
                if (Collision.RayIsCloseToSegment(ray, a, b, threshold, out _))
                {
                    edge = e;
                    return true;
                }
            }
        }
        edge = null;
        return false;
    }

    public bool Pick(Ray ray, out IFace face)
    {
        foreach (var mesh in _meshes)
        {
            foreach (var f in mesh.Faces)
            {
                var verts = mesh.GetFaceVertices(f).ToArray();
                for (var i = 1; i < verts.Length - 1; i++)
                {
                    var v0 = verts[0].Position;
                    var v1 = verts[i].Position;
                    var v2 = verts[i + 1].Position;
                    if (Collision.RayIntersectsTriangle(ref ray, ref v0, ref v1, ref v2, out Vector3 _))
                    {
                        face = f;
                        return true;
                    }
                }
            }
        }
        face = null;
        return false;
    }

    public void RegisterOperation(IGeometryOperation operation) =>
        _operations[operation.Name] = operation;

    public void ApplyOperation(string name, IGeometryMesh mesh)
    {
        if (_operations.TryGetValue(name, out var op) && op.CanApply(mesh))
            op.Apply(mesh);
    }
}
