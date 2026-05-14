using System.Collections.Generic;
using Fluint.Layer.EntityComponentSystem;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Editor.Geometry;

[Initialization(InitializationMethod.Singleton)]
public interface IGeometrySystem : ISystem<IGeometryMesh>, IModule
{
    IReadOnlyCollection<IGeometryMesh> Meshes { get; }
    SelectionMode SelectionMode { get; set; }
    bool RenderSurfaces  { get; set; }
    bool RenderWireframe { get; set; }

    bool Pick(Ray ray, out IVertex vertex);
    bool Pick(Ray ray, out IEdge edge);
    bool Pick(Ray ray, out IFace face);

    void RegisterOperation(IGeometryOperation operation);
    void ApplyOperation(string name, IGeometryMesh mesh);
}
