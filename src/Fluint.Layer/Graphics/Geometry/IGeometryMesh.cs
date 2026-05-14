using System.Collections.Generic;
using Fluint.Layer.EntityComponentSystem;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.Geometry;

[Initialization(InitializationMethod.Scoped)]
public interface IGeometryMesh : IComponent
{
    IReadOnlyList<IVertex> Vertices { get; }
    IReadOnlyList<IEdge> Edges { get; }
    IReadOnlyList<IFace> Faces { get; }

    ShadingMode ShadingMode { get; set; }
    Vector4     BaseColor   { get; set; }
    int         Version     { get; }
    bool        Selected    { get; set; }
    void Invalidate();

    IEnumerable<IHalfEdge> GetVertexStar(IVertex v);
    IEnumerable<IHalfEdge> GetFaceLoop(IFace f);
    IEnumerable<IVertex> GetFaceVertices(IFace f);
    IEnumerable<IFace> GetAdjacentFaces(IFace f);

    IVertex AddVertex(Vector3 position);
    IFace AddFace(params IVertex[] vertices);
    void RemoveVertex(IVertex v);
    void RemoveFace(IFace f);

    PositionNormalUvtidVertex[] ToVertexArray();
}
