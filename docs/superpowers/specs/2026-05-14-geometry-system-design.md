# Geometry System Design
**Date:** 2026-05-14  
**Status:** Approved

## Overview

A CPU-side editable geometry system built on a half-edge mesh (DCEL) data structure. Geometry is always editable — no object/edit mode toggle. Supports non-manifold topology (open meshes, boundary edges, isolated vertices). Positions only in the core structure; normals computed on demand, UVs and other attributes layered separately. Plugs into the existing ECS, tool, gizmo, and rendering pipeline patterns.

## Data Model

### Half-Edge Structure

Each undirected edge is represented as two directed half-edges:

```
IVertex  ──has──▶  IHalfEdge (one outgoing, null if isolated)
IFace    ──has──▶  IHalfEdge (one bordering half-edge)
IEdge    ──has──▶  IHalfEdge (one of its two half-edges)

IHalfEdge
  ├── Origin  : IVertex
  ├── Twin    : IHalfEdge   (opposite direction; null = boundary)
  ├── Next    : IHalfEdge   (next around same face, CCW)
  ├── Prev    : IHalfEdge   (prev around same face)
  └── Face    : IFace       (null = boundary half-edge)
```

### Non-Manifold Cases

| Case | Representation |
|---|---|
| Open mesh / boundary edge | `Twin == null` |
| Isolated vertex | `IVertex.HalfEdge == null` |
| Non-manifold vertex (hourglass) | Multiple fans traversed via twin chains |

### Selection State

Selection lives directly on elements — no separate selection object.

```csharp
IVertex { Vector3 Position; bool Selected; }
IEdge   { bool Selected; }
IFace   { bool Selected; }
```

## Interfaces

All layer interfaces live in `Fluint.Layer`.

### Core Mesh (`Fluint.Layer/Graphics/Geometry/`)

```csharp
public interface IGeometryMesh : IComponent, IModule
{
    IReadOnlyList<IVertex> Vertices { get; }
    IReadOnlyList<IEdge> Edges { get; }
    IReadOnlyList<IFace> Faces { get; }

    // Traversal
    IEnumerable<IHalfEdge> GetVertexStar(IVertex v);
    IEnumerable<IHalfEdge> GetFaceLoop(IFace f);
    IEnumerable<IVertex> GetFaceVertices(IFace f);
    IEnumerable<IFace> GetAdjacentFaces(IFace f);

    // Mutation
    IVertex AddVertex(Vector3 position);
    IFace AddFace(params IVertex[] vertices);
    void RemoveVertex(IVertex v);
    void RemoveFace(IFace f);

    // GPU export
    PositionNormalUvtidVertex[] ToVertexArray();
}
```

### Builder (`Fluint.Layer/Graphics/Geometry/`)

```csharp
[Initialization(InitializationMethod.Scoped)]
public interface IGeometryMeshBuilder : IModule
{
    IGeometryMeshBuilder Vertex(Vector3 position);
    IGeometryMeshBuilder Face(params int[] vertexIndices);
    IGeometryMesh Build();
}
```

Usage:
```csharp
var mesh = builder
    .Vertex(new Vector3(-1, 0, -1))
    .Vertex(new Vector3( 1, 0, -1))
    .Vertex(new Vector3( 1, 0,  1))
    .Vertex(new Vector3(-1, 0,  1))
    .Face(0, 1, 2, 3)
    .Build();
```

### Operations (`Fluint.Layer/Graphics/Geometry/`)

```csharp
public interface IGeometryOperation : IModule
{
    string Name { get; }
    bool CanApply(IGeometryMesh mesh);
    void Apply(IGeometryMesh mesh);
}
```

Initial operations to implement: `ExtrudeOperation`, `SubdivideOperation`, `BevelOperation`, `LoopCutOperation`, `MergeOperation`, `DeleteOperation`. Each is a separate class registered with `IGeometrySystem`.

### System (`Fluint.Layer/Editor/Geometry/`)

```csharp
[Initialization(InitializationMethod.Singleton)]
public interface IGeometrySystem : ISystem<IGeometryMesh>, IModule
{
    IReadOnlyCollection<IGeometryMesh> Meshes { get; }
    SelectionMode SelectionMode { get; set; }

    bool Pick(Ray ray, out IVertex vertex);
    bool Pick(Ray ray, out IEdge edge);
    bool Pick(Ray ray, out IFace face);

    void RegisterOperation(IGeometryOperation operation);
    void ApplyOperation(string name, IGeometryMesh mesh);
}

public enum SelectionMode { Vertex, Edge, Face }
```

### Renderer (`Fluint.Layer/Graphics/Renderers/`)

```csharp
[Initialization(InitializationMethod.Scoped)]
public interface IGeometryRenderer : IRenderer, IModule { }
```

## Implementations

### `HalfEdgeMesh` (`Fluint.Graphics.Base/Geometry/`)

- Maintains `List<Vertex>`, `List<Edge>`, `List<Face>`, `List<HalfEdge>` internally
- `AddFace(vertices[])` wires all half-edges, sets twins where matching edges exist, handles boundary
- `RemoveVertex` / `RemoveFace` cleans up dangling half-edges, preserves boundary half-edges where needed
- `ToVertexArray()` triangulates faces (fan triangulation), computes face normals per triangle

### `HalfEdgeMeshBuilder` (`Fluint.Graphics.Base/Geometry/`)

- Collects vertex positions and face index lists
- On `Build()` creates an `IGeometryMesh` via DI, calls `AddVertex` and `AddFace` in order

### `GeometryPrimitives` (`Fluint.Graphics.Base/Geometry/`)

Static factory methods — take an `IGeometryMeshBuilder` and return a built `IGeometryMesh`:

```csharp
public static class GeometryPrimitives
{
    public static IGeometryMesh Box(IGeometryMeshBuilder b, Vector3 size);
    public static IGeometryMesh Sphere(IGeometryMeshBuilder b, float radius, int segments);
    public static IGeometryMesh Cylinder(IGeometryMeshBuilder b, float radius, float height, int segments);
    public static IGeometryMesh FromSketch(IGeometryMeshBuilder b, ISketch sketch, float depth);
}
```

`FromSketch` is the bridge from the existing `ISketch`/`IPolygon` system into editable geometry.

### `GeometrySystem` (`Fluint.Editor.Base/Geometry/`)

- Maintains the registered meshes list (implements `ISystem<IGeometryMesh>`)
- `Pick` methods cast a ray against vertex/edge/face bounding volumes using `Collision` utilities already in the codebase
- Holds a dictionary of registered `IGeometryOperation` implementations keyed by name

### `GeometryRenderer` (`Fluint.Graphics.Base/Renderers/`)

- Each tick: asks `IGeometrySystem` for all meshes, calls `ToVertexArray()`, uploads to a `IVertexBuffer`, draws
- Selected elements get a second highlight pass (different color / wireframe overlay)
- Plugs into `ViewportRenderer` the same way `IGizmoRenderer` and `ISketchRenderer` do

### `EditTool` (`Fluint.Editor.Base/Tools/`)

- Implements `ITool`, registered with the tool system
- Each tick: ray-picks using `IGeometrySystem.Pick`, toggles `Selected` on hit elements
- Rebuilds gizmo handles from current selection via `IGizmoProvider`:
  - Selected vertex → `IGizmoCube` at position
  - Selected edge → `IGizmoLine` A→B + midpoint `IGizmoCube`
  - Selected face → `IGizmoCube` at face centroid
- Drag on a selected handle → moves selected elements by mutating `IVertex.Position` directly

## Pipeline Integration

In `ViewportRenderer.cs`, add geometry renderer to the pipeline:

```csharp
var geometryRenderer = packet.CreateScoped<IGeometryRenderer>();
geometryRenderer.Viewport = _viewport;
Pipeline.Renderers.Add(geometryRenderer); // before gizmo renderer
```

## Assimp Integration

`AssimpImporter` gets a second import method:

```csharp
public IGeometryMesh[] ImportGeometry(string fileName);
```

Feeds Assimp vertex positions and face index lists into `IGeometryMeshBuilder`. Runs alongside the existing `Import()` method — no breaking change.

## Project Layout

```
Fluint.Layer/Graphics/Geometry/
  IGeometryMesh.cs
  IGeometryMeshBuilder.cs
  IGeometryOperation.cs
  IVertex.cs
  IEdge.cs
  IFace.cs
  IHalfEdge.cs

Fluint.Layer/Editor/Geometry/
  IGeometrySystem.cs
  SelectionMode.cs

Fluint.Layer/Graphics/Renderers/
  IGeometryRenderer.cs

Fluint.Graphics.Base/Geometry/
  HalfEdgeMesh.cs
  HalfEdgeMeshBuilder.cs
  GeometryPrimitives.cs
  Vertex.cs
  Edge.cs
  Face.cs
  HalfEdge.cs

Fluint.Editor.Base/Geometry/
  GeometrySystem.cs

Fluint.Editor.Base/Tools/
  EditTool.cs

Fluint.Graphics.Base/Renderers/
  GeometryRenderer.cs
```

## What Is Explicitly Out of Scope

- UV coordinates and vertex colors (layered attribute system, future work)
- Smooth normals / split normals (computed flat per face for now)
- Undo/redo (separate system, future work)
- Physics/collision mesh generation (consumer concern, not geometry system)
