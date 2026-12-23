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

    // Picking returns the hit nearest to the ray's origin, across every mesh.
    bool Pick(Ray ray, out IVertex vertex);
    bool Pick(Ray ray, out IEdge edge);
    bool Pick(Ray ray, out IFace face);

    // The same, looking only inside one mesh (Edit mode picks inside the active mesh).
    bool Pick(Ray ray, IGeometryMesh mesh, out IVertex vertex);
    bool Pick(Ray ray, IGeometryMesh mesh, out IEdge edge);
    bool Pick(Ray ray, IGeometryMesh mesh, out IFace face);

    void RegisterOperation(IGeometryOperation operation);
    void ApplyOperation(string name, IGeometryMesh mesh);

    // Editor mode
    IGeometryMesh ActiveMesh { get; set; }
    int SelectionVersion { get; }

    // Object mode
    bool PickMesh(Ray ray, out IGeometryMesh mesh);
    void SelectMesh(IGeometryMesh mesh, bool additive = false);
    void DeselectAllMeshes();

    // Edit mode
    void Select(IGeometryMesh mesh, IVertex v,  bool additive = false);
    void Select(IGeometryMesh mesh, IEdge e,    bool additive = false);
    void Select(IGeometryMesh mesh, IFace f,    bool additive = false);
    void SelectAll();
    void DeselectAll();

    void InvalidateGeometry();
}
