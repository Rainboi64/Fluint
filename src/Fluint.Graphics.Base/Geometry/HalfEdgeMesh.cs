using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.EntityComponentSystem;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public class HalfEdgeMesh : IGeometryMesh
{
    public IEntity Entity { get; set; }
    private readonly List<GeometryVertex> _vertices = new();
    private readonly List<GeometryEdge> _edges = new();
    private readonly List<GeometryFace> _faces = new();
    private readonly List<GeometryHalfEdge> _halfEdges = new();
    private readonly Dictionary<(IVertex, IVertex), GeometryHalfEdge> _halfEdgeMap = new();

    private int _version;

    public ShadingMode ShadingMode { get; set; } = ShadingMode.Flat;
    public Vector4     BaseColor   { get; set; } = new Vector4(0.7f, 0.7f, 0.7f, 1.0f);
    public int         Version     => _version;
    public bool        Selected    { get; set; }
    public void Invalidate() => _version++;

    public IReadOnlyList<IVertex> Vertices => _vertices;
    public IReadOnlyList<IEdge> Edges => _edges;
    public IReadOnlyList<IFace> Faces => _faces;

    public IVertex AddVertex(Vector3 position)
    {
        _version++;
        var v = new GeometryVertex { Position = position };
        _vertices.Add(v);
        return v;
    }

    public IFace AddFace(params IVertex[] vertices)
    {
        _version++;
        var n = vertices.Length;
        var halfEdges = new GeometryHalfEdge[n];

        for (var i = 0; i < n; i++)
        {
            halfEdges[i] = new GeometryHalfEdge { Origin = vertices[i] };
            _halfEdges.Add(halfEdges[i]);
        }

        for (var i = 0; i < n; i++)
        {
            halfEdges[i].Next = halfEdges[(i + 1) % n];
            halfEdges[i].Prev = halfEdges[(i - 1 + n) % n];
        }

        var face = new GeometryFace { HalfEdge = halfEdges[0] };
        _faces.Add(face);

        foreach (var he in halfEdges)
            he.Face = face;

        for (var i = 0; i < n; i++)
        {
            var v = (GeometryVertex)vertices[i];
            if (v.HalfEdge == null)
                v.HalfEdge = halfEdges[i];
        }

        for (var i = 0; i < n; i++)
        {
            var he = halfEdges[i];
            var origin = he.Origin;
            var dest = halfEdges[(i + 1) % n].Origin;

            if (_halfEdgeMap.TryGetValue((dest, origin), out var twin))
            {
                he.Twin = twin;
                twin.Twin = he;
                he.Edge = twin.Edge;
            }
            else
            {
                var edge = new GeometryEdge { HalfEdge = he };
                he.Edge = edge;
                _edges.Add(edge);
            }

            _halfEdgeMap[(origin, dest)] = he;
        }

        return face;
    }

    public void RemoveFace(IFace f)
    {
        _version++;
        foreach (var he in GetFaceLoop(f).ToList())
            ((GeometryHalfEdge)he).Face = null;
        _faces.Remove((GeometryFace)f);
    }

    public void RemoveVertex(IVertex v)
    {
        _version++;
        var adjacentFaces = GetVertexStar(v)
            .Where(he => he.Face != null)
            .Select(he => he.Face)
            .Distinct()
            .ToList();

        foreach (var f in adjacentFaces)
            RemoveFace(f);

        ((GeometryVertex)v).HalfEdge = null;
        _vertices.Remove((GeometryVertex)v);
    }

    public IEnumerable<IHalfEdge> GetFaceLoop(IFace f)
    {
        var start = f.HalfEdge;
        var current = start;
        do
        {
            yield return current;
            current = current.Next;
        } while (current != start);
    }

    public IEnumerable<IVertex> GetFaceVertices(IFace f)
    {
        foreach (var he in GetFaceLoop(f))
            yield return he.Origin;
    }

    public IEnumerable<IFace> GetAdjacentFaces(IFace f)
    {
        foreach (var he in GetFaceLoop(f))
        {
            if (he.Twin?.Face != null)
                yield return he.Twin.Face;
        }
    }

    public IEnumerable<IHalfEdge> GetVertexStar(IVertex v)
    {
        if (v.HalfEdge is null) yield break;
        var start = v.HalfEdge;
        var current = start;
        var hitBoundary = false;

        do
        {
            yield return current;
            if (current.Twin is null) { hitBoundary = true; break; }
            current = current.Twin.Next;
        } while (current != start);

        if (!hitBoundary) yield break;

        // Walk backward via Prev.Twin to capture the other side of a boundary vertex
        current = start.Prev?.Twin;
        while (current != null && current != start)
        {
            yield return current;
            current = current.Prev?.Twin;
        }
    }

    public PositionNormalUvtidVertex[] ToVertexArray()
    {
        var result = new List<PositionNormalUvtidVertex>();
        foreach (var face in _faces)
        {
            var verts = GetFaceVertices(face).ToArray();
            if (verts.Length < 3) continue;

            var normal = Vector3.Normalize(
                Vector3.Cross(
                    verts[1].Position - verts[0].Position,
                    verts[2].Position - verts[0].Position));

            for (var i = 1; i < verts.Length - 1; i++)
            {
                result.Add(new PositionNormalUvtidVertex(verts[0].Position, normal, Vector2.Zero, 0));
                result.Add(new PositionNormalUvtidVertex(verts[i].Position, normal, Vector2.Zero, 0));
                result.Add(new PositionNormalUvtidVertex(verts[i + 1].Position, normal, Vector2.Zero, 0));
            }
        }
        return result.ToArray();
    }
}
