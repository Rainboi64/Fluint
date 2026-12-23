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

    public void Purge(IGeometryMesh component)
    {
        _meshes.Remove(component);
        if (ReferenceEquals(ActiveMesh, component))
        {
            ActiveMesh = null;
        }
    }

    // ── Picking ──────────────────────────────────────────────────────────
    //
    // A pick ray usually passes several candidates: the front and the back of a cube, or two meshes that
    // overlap on screen. Every method here looks at all of them and keeps the one with the smallest distance
    // along the ray, which is the one the user sees under the cursor. Returning the first match instead
    // returns whatever happens to come first in the list.

    private const float VertexPickRadius = 0.15f;
    private const float EdgePickRadius   = 0.1f;

    public bool Pick(Ray ray, out IVertex vertex)
    {
        vertex = null;
        var nearest = float.MaxValue;
        foreach (var mesh in _meshes)
        {
            PickNearest(mesh, ray, ref vertex, ref nearest);
        }
        return vertex is not null;
    }

    public bool Pick(Ray ray, out IEdge edge)
    {
        edge = null;
        var nearest = float.MaxValue;
        foreach (var mesh in _meshes)
        {
            PickNearest(mesh, ray, ref edge, ref nearest);
        }
        return edge is not null;
    }

    public bool Pick(Ray ray, out IFace face)
    {
        face = null;
        var nearest = float.MaxValue;
        foreach (var mesh in _meshes)
        {
            PickNearest(mesh, ray, ref face, ref nearest);
        }
        return face is not null;
    }

    public bool Pick(Ray ray, IGeometryMesh mesh, out IVertex vertex)
    {
        vertex = null;
        var nearest = float.MaxValue;
        if (mesh is not null) PickNearest(mesh, ray, ref vertex, ref nearest);
        return vertex is not null;
    }

    public bool Pick(Ray ray, IGeometryMesh mesh, out IEdge edge)
    {
        edge = null;
        var nearest = float.MaxValue;
        if (mesh is not null) PickNearest(mesh, ray, ref edge, ref nearest);
        return edge is not null;
    }

    public bool Pick(Ray ray, IGeometryMesh mesh, out IFace face)
    {
        face = null;
        var nearest = float.MaxValue;
        if (mesh is not null) PickNearest(mesh, ray, ref face, ref nearest);
        return face is not null;
    }

    // Each PickNearest replaces `best` only when it finds something closer than `nearest`, so the same pair
    // can be carried across several meshes.

    private static void PickNearest(IGeometryMesh mesh, Ray ray, ref IVertex best, ref float nearest)
    {
        foreach (var v in mesh.Vertices)
        {
            var along   = MathF.Max(0f, Vector3.Dot(v.Position - ray.Position, ray.Direction));
            var closest = ray.Position + ray.Direction * along;
            if ((v.Position - closest).Length() >= VertexPickRadius || along >= nearest) continue;

            nearest = along;
            best    = v;
        }
    }

    private static void PickNearest(IGeometryMesh mesh, Ray ray, ref IEdge best, ref float nearest)
    {
        foreach (var e in mesh.Edges)
        {
            // An edge runs from its half-edge's origin to the next half-edge's origin. The twin is the same
            // edge seen from the neighbouring face, and an edge on the border of a mesh has no twin.
            if (e.HalfEdge?.Next is null) continue;

            var a = e.HalfEdge.Origin.Position;
            var b = e.HalfEdge.Next.Origin.Position;
            var distance = Collision.DistanceRayToSegment(ref ray, ref a, ref b, out var along);
            if (distance >= EdgePickRadius || along >= nearest) continue;

            nearest = along;
            best    = e;
        }
    }

    private static void PickNearest(IGeometryMesh mesh, Ray ray, ref IFace best, ref float nearest)
    {
        foreach (var f in mesh.Faces)
        {
            var verts = mesh.GetFaceVertices(f).ToArray();
            for (var i = 1; i < verts.Length - 1; i++)
            {
                var v0 = verts[0].Position;
                var v1 = verts[i].Position;
                var v2 = verts[i + 1].Position;
                if (!Collision.RayIntersectsTriangle(ref ray, ref v0, ref v1, ref v2, out float along)) continue;
                if (along >= nearest) continue;

                nearest = along;
                best    = f;
            }
        }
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

    /// <summary>
    ///     The mesh Edit mode works on. Set by <see cref="SelectMesh" />; it stays active when the mesh is
    ///     deselected and is cleared when the mesh is removed.
    /// </summary>
    public IGeometryMesh ActiveMesh { get; set; }
    public int SelectionVersion => _selectionVersion;

    public bool PickMesh(Ray ray, out IGeometryMesh mesh)
    {
        mesh = null;
        var nearest = float.MaxValue;
        foreach (var m in _meshes)
        {
            IFace face = null;
            var before = nearest;
            PickNearest(m, ray, ref face, ref nearest);
            if (nearest < before)
            {
                mesh = m;
            }
        }
        return mesh is not null;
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

        // The mesh selected last is the active one: the mesh Edit mode works on.
        ActiveMesh = mesh;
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
        // "No mesh" is a normal case (nothing is active yet), and it has nothing to clear.
        if (mesh is null)
        {
            return;
        }

        foreach (var v in mesh.Vertices)
        {
            v.Selected = false;
        }

        foreach (var e in mesh.Edges)
        {
            e.Selected = false;
        }

        foreach (var f in mesh.Faces)
        {
            f.Selected = false;
        }
    }
}
