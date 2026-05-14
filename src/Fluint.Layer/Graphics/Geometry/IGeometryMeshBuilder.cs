using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.Geometry;

[Initialization(InitializationMethod.Scoped)]
public interface IGeometryMeshBuilder : IModule
{
    IGeometryMeshBuilder Vertex(Vector3 position);
    IGeometryMeshBuilder Face(params int[] vertexIndices);
    IGeometryMesh Build();
}
