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
        {
            op.Apply(mesh);
        }
    }

    // ── Selection ────────────────────────────────────────────────────────

    private int _selectionVersion;
    public IGeometryMesh ActiveMesh { get; set; }
    public int SelectionVersion => _selectionVersion;

    public bool PickMesh(Ray ray, out IGeometryMesh mesh)
    {
        foreach (var m in _meshes)
        {
            if (Pick(ray, out IFace _))
            {
                mesh = m;
                return true;
            }
        }
        mesh = null;
        return false;
    }

    public void SelectMesh(IGeometryMesh mesh, bool additive = false)
    {
        if (!additive)
        {
            foreach (var m in _meshes)
            {
                m.Selected = false;
            }
        }

        mesh.Selected = true;
        _selectionVersion++;
    }

    public void DeselectAllMeshes()
    {
        foreach (var m in _meshes)
        {
            m.Selected = false;
        }

        _selectionVersion++;
    }

    public void Select(IGeometryMesh mesh, IVertex v, bool additive = false)
    {
        if (!additive)
        {
            ClearEditSelection(mesh);
        }

        v.Selected = true;
        _selectionVersion++;
    }

    public void Select(IGeometryMesh mesh, IEdge e, bool additive = false)
    {
        if (!additive)
        {
            ClearEditSelection(mesh);
        }

        e.Selected = true;
        _selectionVersion++;
    }

    public void Select(IGeometryMesh mesh, IFace f, bool additive = false)
    {
        if (!additive)
        {
            ClearEditSelection(mesh);
        }

        f.Selected = true;
        _selectionVersion++;
    }

    public void SelectAll()
    {
        foreach (var mesh in _meshes)
        {
            if (SelectionMode == SelectionMode.Vertex)
            {
                foreach (var v in mesh.Vertices)
                {
                    v.Selected = true;
                }
            }
            else if (SelectionMode == SelectionMode.Edge)
            {
                foreach (var e in mesh.Edges)
                {
                    e.Selected = true;
                }
            }
            else
            {
                foreach (var f in mesh.Faces)
                {
                    f.Selected = true;
                }
            }
        }
        _selectionVersion++;
    }

    public void DeselectAll()
    {
        foreach (var mesh in _meshes)
        {
            ClearEditSelection(mesh);
        }

        _selectionVersion++;
    }

    public void InvalidateGeometry()
    {
        foreach (var mesh in _meshes)
        {
            mesh.Invalidate();
        }
    }

    private static void ClearEditSelection(IGeometryMesh mesh)
    {
        foreach (var v in mesh?.Vertices)
        {
            if (v is not null)
            {
                v.Selected = false;
            }
        }

        foreach (var e in mesh?.Edges)
        {
            if (e is not null)
            {
                e.Selected = false;
            }
        }

        foreach (var f in mesh?.Faces)
        {
            if (f is not null)
            {
                f.Selected = false;
            }
        }
    }
}
