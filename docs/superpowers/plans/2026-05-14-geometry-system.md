1# Geometry System Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement a half-edge mesh geometry system with always-on vertex/edge/face selection handles, plugged into the existing ECS, tool, gizmo, and rendering pipeline.

**Architecture:** A CPU-side half-edge mesh (`HalfEdgeMesh`) stores editable topology and positions. A fluent builder creates meshes procedurally or from imported data. A singleton `GeometrySystem` manages all meshes and handles picking. A `GeometryRenderer` renders wireframes via the existing `LineRenderer` base. An `EditTool` maps mouse interactions to selection and drag mutations.

**Tech Stack:** C# / .NET 6, existing `Fluint.Layer.Mathematics` (Vector3, Ray, Collision), `Fluint.Layer.Graphics.API` (PositionNormalUvtidVertex), existing DI/ECS/tool/gizmo infrastructure, xUnit for tests.

---

## File Map

**New — Layer interfaces (`src/Fluint.Layer/`):**
- `Graphics/Geometry/IHalfEdge.cs` — directed half-edge with origin/twin/next/prev/face
- `Graphics/Geometry/IVertex.cs` — position + selection + outgoing half-edge
- `Graphics/Geometry/IEdge.cs` — undirected edge + selection
- `Graphics/Geometry/IFace.cs` — face + selection + one half-edge
- `Graphics/Geometry/IGeometryMesh.cs` — traversal, mutation, GPU export
- `Graphics/Geometry/IGeometryMeshBuilder.cs` — fluent builder interface
- `Graphics/Geometry/IGeometryOperation.cs` — named operation interface
- `Editor/Geometry/IGeometrySystem.cs` — singleton system, pick, operations
- `Editor/Geometry/SelectionMode.cs` — Vertex | Edge | Face enum
- `Graphics/Renderers/IGeometryRenderer.cs` — marker interface for renderer

**New — Implementations (`src/Fluint.Graphics.Base/Geometry/`):**
- `GeometryHalfEdge.cs` — concrete IHalfEdge
- `GeometryVertex.cs` — concrete IVertex
- `GeometryEdge.cs` — concrete IEdge
- `GeometryFace.cs` — concrete IFace
- `HalfEdgeMesh.cs` — full half-edge mesh: add, traverse, remove, export
- `HalfEdgeMeshBuilder.cs` — fluent builder implementation

**New — Primitives + System + Renderer:**
- `src/Fluint.Graphics.Base/Geometry/GeometryPrimitives.cs` — Box, Cylinder, Sphere, FromSketch
- `src/Fluint.Editor.Base/Geometry/GeometrySystem.cs` — IGeometrySystem implementation
- `src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs` — wireframe renderer

**New — Tool:**
- `src/Fluint.Editor.Base/Tools/EditTool.cs` — ITool for select + drag

**Modified:**
- `src/Fluint.Editor.Base/ViewportRenderer.cs` — add GeometryRenderer to pipeline
- `src/Fluint.IO.Base/AssimpImporter.cs` — add ImportGeometry method

**New — Tests:**
- `tests/Fluint.Implementation.Geometry.Tests/Fluint.Implementation.Geometry.Tests.csproj`
- `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs`
- `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshBuilderTests.cs`
- `tests/Fluint.Implementation.Geometry.Tests/GeometryPrimitivesTests.cs`

---

## Task 1: Layer interfaces — element types

**Files:**
- Create: `src/Fluint.Layer/Graphics/Geometry/IHalfEdge.cs`
- Create: `src/Fluint.Layer/Graphics/Geometry/IVertex.cs`
- Create: `src/Fluint.Layer/Graphics/Geometry/IEdge.cs`
- Create: `src/Fluint.Layer/Graphics/Geometry/IFace.cs`

- [ ] **Step 1: Create IHalfEdge**

```csharp
// src/Fluint.Layer/Graphics/Geometry/IHalfEdge.cs
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.Geometry;

public interface IHalfEdge
{
    IVertex Origin { get; }
    IHalfEdge Twin { get; }
    IHalfEdge Next { get; }
    IHalfEdge Prev { get; }
    IFace Face { get; }
}
```

- [ ] **Step 2: Create IVertex**

```csharp
// src/Fluint.Layer/Graphics/Geometry/IVertex.cs
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.Geometry;

public interface IVertex
{
    Vector3 Position { get; set; }
    bool Selected { get; set; }
    IHalfEdge HalfEdge { get; }
}
```

- [ ] **Step 3: Create IEdge**

```csharp
// src/Fluint.Layer/Graphics/Geometry/IEdge.cs
namespace Fluint.Layer.Graphics.Geometry;

public interface IEdge
{
    IHalfEdge HalfEdge { get; }
    bool Selected { get; set; }
}
```

- [ ] **Step 4: Create IFace**

```csharp
// src/Fluint.Layer/Graphics/Geometry/IFace.cs
namespace Fluint.Layer.Graphics.Geometry;

public interface IFace
{
    IHalfEdge HalfEdge { get; }
    bool Selected { get; set; }
}
```

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Layer/Graphics/Geometry/
git commit -m "feat: add half-edge element layer interfaces"
```

---

## Task 2: Layer interfaces — mesh, builder, operation, system, renderer

**Files:**
- Create: `src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs`
- Create: `src/Fluint.Layer/Graphics/Geometry/IGeometryMeshBuilder.cs`
- Create: `src/Fluint.Layer/Graphics/Geometry/IGeometryOperation.cs`
- Create: `src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs`
- Create: `src/Fluint.Layer/Editor/Geometry/SelectionMode.cs`
- Create: `src/Fluint.Layer/Graphics/Renderers/IGeometryRenderer.cs`

- [ ] **Step 1: Create IGeometryMesh**

```csharp
// src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs
using System.Collections.Generic;
using Fluint.Layer.EntityComponentSystem;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.Geometry;

public interface IGeometryMesh : IComponent
{
    IReadOnlyList<IVertex> Vertices { get; }
    IReadOnlyList<IEdge> Edges { get; }
    IReadOnlyList<IFace> Faces { get; }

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
```

- [ ] **Step 2: Create IGeometryMeshBuilder**

```csharp
// src/Fluint.Layer/Graphics/Geometry/IGeometryMeshBuilder.cs
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Graphics.Geometry;

[Initialization(InitializationMethod.Scoped)]
public interface IGeometryMeshBuilder : IModule
{
    IGeometryMeshBuilder Vertex(Vector3 position);
    IGeometryMeshBuilder Face(params int[] vertexIndices);
    IGeometryMesh Build();
}
```

- [ ] **Step 3: Create IGeometryOperation**

```csharp
// src/Fluint.Layer/Graphics/Geometry/IGeometryOperation.cs
namespace Fluint.Layer.Graphics.Geometry;

public interface IGeometryOperation
{
    string Name { get; }
    bool CanApply(IGeometryMesh mesh);
    void Apply(IGeometryMesh mesh);
}
```

- [ ] **Step 4: Create SelectionMode**

```csharp
// src/Fluint.Layer/Editor/Geometry/SelectionMode.cs
namespace Fluint.Layer.Editor.Geometry;

public enum SelectionMode { Vertex, Edge, Face }
```

- [ ] **Step 5: Create IGeometrySystem**

```csharp
// src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs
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

    bool Pick(Ray ray, out IVertex vertex);
    bool Pick(Ray ray, out IEdge edge);
    bool Pick(Ray ray, out IFace face);

    void RegisterOperation(IGeometryOperation operation);
    void ApplyOperation(string name, IGeometryMesh mesh);
}
```

- [ ] **Step 6: Create IGeometryRenderer**

```csharp
// src/Fluint.Layer/Graphics/Renderers/IGeometryRenderer.cs
namespace Fluint.Layer.Graphics.Renderers;

[Initialization(InitializationMethod.Scoped)]
public interface IGeometryRenderer : IRenderer, IModule { }
```

- [ ] **Step 7: Commit**

```bash
git add src/Fluint.Layer/Graphics/Geometry/ src/Fluint.Layer/Editor/Geometry/ src/Fluint.Layer/Graphics/Renderers/IGeometryRenderer.cs
git commit -m "feat: add geometry mesh, builder, operation, system, renderer interfaces"
```

---

## Task 3: Test project + concrete element types

**Files:**
- Create: `tests/Fluint.Implementation.Geometry.Tests/Fluint.Implementation.Geometry.Tests.csproj`
- Create: `src/Fluint.Graphics.Base/Geometry/GeometryHalfEdge.cs`
- Create: `src/Fluint.Graphics.Base/Geometry/GeometryVertex.cs`
- Create: `src/Fluint.Graphics.Base/Geometry/GeometryEdge.cs`
- Create: `src/Fluint.Graphics.Base/Geometry/GeometryFace.cs`

- [ ] **Step 1: Create test project**

```xml
<!-- tests/Fluint.Implementation.Geometry.Tests/Fluint.Implementation.Geometry.Tests.csproj -->
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net6.0</TargetFramework>
        <IsPackable>false</IsPackable>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="xunit" Version="2.4.1"/>
        <PackageReference Include="xunit.runner.visualstudio" Version="2.4.5">
            <PrivateAssets>all</PrivateAssets>
            <IncludeAssets>runtime; build; native; contentfiles; analyzers</IncludeAssets>
        </PackageReference>
        <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.0.0"/>
    </ItemGroup>
    <ItemGroup>
        <ProjectReference Include="..\..\src\Fluint.Graphics.Base\Fluint.Graphics.Base.csproj"/>
    </ItemGroup>
</Project>
```

Add the test project to the solution:
```bash
dotnet sln /Users/yaman/Developer/Fluint/Fluint.sln add tests/Fluint.Implementation.Geometry.Tests/Fluint.Implementation.Geometry.Tests.csproj
```

- [ ] **Step 2: Create GeometryHalfEdge**

```csharp
// src/Fluint.Graphics.Base/Geometry/GeometryHalfEdge.cs
using Fluint.Layer.Graphics.Geometry;

namespace Fluint.Graphics.Base.Geometry;

public class GeometryHalfEdge : IHalfEdge
{
    public IVertex Origin { get; internal set; }
    public IHalfEdge Twin { get; internal set; }
    public IHalfEdge Next { get; internal set; }
    public IHalfEdge Prev { get; internal set; }
    public IFace Face { get; internal set; }
    internal GeometryEdge Edge { get; set; }
}
```

- [ ] **Step 3: Create GeometryVertex**

```csharp
// src/Fluint.Graphics.Base/Geometry/GeometryVertex.cs
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public class GeometryVertex : IVertex
{
    public Vector3 Position { get; set; }
    public bool Selected { get; set; }
    public IHalfEdge HalfEdge { get; internal set; }
}
```

- [ ] **Step 4: Create GeometryEdge**

```csharp
// src/Fluint.Graphics.Base/Geometry/GeometryEdge.cs
using Fluint.Layer.Graphics.Geometry;

namespace Fluint.Graphics.Base.Geometry;

public class GeometryEdge : IEdge
{
    public IHalfEdge HalfEdge { get; internal set; }
    public bool Selected { get; set; }
}
```

- [ ] **Step 5: Create GeometryFace**

```csharp
// src/Fluint.Graphics.Base/Geometry/GeometryFace.cs
using Fluint.Layer.Graphics.Geometry;

namespace Fluint.Graphics.Base.Geometry;

public class GeometryFace : IFace
{
    public IHalfEdge HalfEdge { get; internal set; }
    public bool Selected { get; set; }
}
```

- [ ] **Step 6: Commit**

```bash
git add tests/Fluint.Implementation.Geometry.Tests/ src/Fluint.Graphics.Base/Geometry/Geometry*.cs Fluint.sln
git commit -m "feat: add test project and concrete geometry element types"
```

---

## Task 4: HalfEdgeMesh — AddVertex + AddFace with twin wiring

**Files:**
- Create: `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs`
- Create: `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
// tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs
using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class HalfEdgeMeshTests
{
    [Fact]
    public void AddVertex_IncreasesVertexCount()
    {
        var mesh = new HalfEdgeMesh();
        mesh.AddVertex(Vector3.Zero);
        Assert.Single(mesh.Vertices);
    }

    [Fact]
    public void AddFace_Triangle_CreatesFaceAndEdgesAndHalfEdges()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
        mesh.AddFace(v0, v1, v2);

        Assert.Single(mesh.Faces);
        Assert.Equal(3, mesh.Edges.Count);
    }

    [Fact]
    public void AddFace_SharedEdge_WiresTwins()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(1, 1, 0));

        mesh.AddFace(v0, v1, v2);
        mesh.AddFace(v1, v3, v2);

        // Shared edge v1→v2 / v2→v1 should be twinned
        var he = mesh.Faces[0].HalfEdge;
        var loop = new[] { he, he.Next, he.Next.Next };
        var sharedHe = loop.FirstOrDefault(h => h.Origin == v1 && h.Next.Origin == v2);
        Assert.NotNull(sharedHe);
        Assert.NotNull(sharedHe.Twin);
        Assert.Equal(v2, sharedHe.Twin.Origin);
    }

    [Fact]
    public void AddFace_BoundaryEdge_HasNullTwin()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        mesh.AddFace(v0, v1, v2);

        var he = mesh.Faces[0].HalfEdge;
        // All edges of a lone triangle are boundary
        Assert.Null(he.Twin);
        Assert.Null(he.Next.Twin);
        Assert.Null(he.Next.Next.Twin);
    }

    [Fact]
    public void AddFace_NextPrevChainIsConsistent()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(Vector3.Zero);
        var v1 = mesh.AddVertex(Vector3.UnitX);
        var v2 = mesh.AddVertex(Vector3.UnitY);
        var face = mesh.AddFace(v0, v1, v2);

        var h0 = face.HalfEdge;
        Assert.Equal(h0, h0.Next.Next.Next);      // loop closes
        Assert.Equal(h0, h0.Prev.Prev.Prev);      // prev loop closes
        Assert.Equal(h0, h0.Next.Prev);           // next.prev = self
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

```bash
cd /Users/yaman/Developer/Fluint
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: build failure (`HalfEdgeMesh` not found).

- [ ] **Step 3: Implement HalfEdgeMesh (AddVertex + AddFace)**

```csharp
// src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public class HalfEdgeMesh : IGeometryMesh
{
    private readonly List<GeometryVertex> _vertices = new();
    private readonly List<GeometryEdge> _edges = new();
    private readonly List<GeometryFace> _faces = new();
    private readonly List<GeometryHalfEdge> _halfEdges = new();
    private readonly Dictionary<(IVertex, IVertex), GeometryHalfEdge> _halfEdgeMap = new();

    public IReadOnlyList<IVertex> Vertices => _vertices;
    public IReadOnlyList<IEdge> Edges => _edges;
    public IReadOnlyList<IFace> Faces => _faces;

    public IVertex AddVertex(Vector3 position)
    {
        var v = new GeometryVertex { Position = position };
        _vertices.Add(v);
        return v;
    }

    public IFace AddFace(params IVertex[] vertices)
    {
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

    public void RemoveVertex(IVertex v) => throw new System.NotImplementedException();
    public void RemoveFace(IFace f) => throw new System.NotImplementedException();
    public IEnumerable<IHalfEdge> GetVertexStar(IVertex v) => throw new System.NotImplementedException();
    public IEnumerable<IHalfEdge> GetFaceLoop(IFace f) => throw new System.NotImplementedException();
    public IEnumerable<IVertex> GetFaceVertices(IFace f) => throw new System.NotImplementedException();
    public IEnumerable<IFace> GetAdjacentFaces(IFace f) => throw new System.NotImplementedException();
    public PositionNormalUvtidVertex[] ToVertexArray() => throw new System.NotImplementedException();
}
```

- [ ] **Step 4: Run tests**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: all 5 tests PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs
git commit -m "feat: implement HalfEdgeMesh AddVertex and AddFace with twin wiring"
```

---

## Task 5: HalfEdgeMesh — traversal

**Files:**
- Modify: `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs` (replace stubs)
- Modify: `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs` (add tests)

- [ ] **Step 1: Add failing traversal tests**

Add to `HalfEdgeMeshTests.cs`:

```csharp
[Fact]
public void GetFaceLoop_Triangle_YieldsThreeHalfEdges()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(Vector3.Zero);
    var v1 = mesh.AddVertex(Vector3.UnitX);
    var v2 = mesh.AddVertex(Vector3.UnitY);
    var face = mesh.AddFace(v0, v1, v2);

    var loop = mesh.GetFaceLoop(face).ToList();
    Assert.Equal(3, loop.Count);
}

[Fact]
public void GetFaceVertices_Quad_YieldsFourVerticesInOrder()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
    var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
    var v2 = mesh.AddVertex(new Vector3(1, 1, 0));
    var v3 = mesh.AddVertex(new Vector3(0, 1, 0));
    var face = mesh.AddFace(v0, v1, v2, v3);

    var verts = mesh.GetFaceVertices(face).ToList();
    Assert.Equal(new[] { v0, v1, v2, v3 }, verts);
}

[Fact]
public void GetAdjacentFaces_TwoTriangles_FindsNeighbour()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
    var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
    var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
    var v3 = mesh.AddVertex(new Vector3(1, 1, 0));
    var f0 = mesh.AddFace(v0, v1, v2);
    var f1 = mesh.AddFace(v1, v3, v2);

    var neighbours = mesh.GetAdjacentFaces(f0).ToList();
    Assert.Contains(f1, neighbours);
}

[Fact]
public void GetVertexStar_IsolatedVertex_YieldsNothing()
{
    var mesh = new HalfEdgeMesh();
    var v = mesh.AddVertex(Vector3.Zero);
    Assert.Empty(mesh.GetVertexStar(v));
}

[Fact]
public void GetVertexStar_SharedVertex_YieldsBothOutgoingHalfEdges()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
    var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
    var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
    var v3 = mesh.AddVertex(new Vector3(-1, 0, 0));
    mesh.AddFace(v0, v1, v2);
    mesh.AddFace(v0, v2, v3);

    var star = mesh.GetVertexStar(v0).ToList();
    Assert.True(star.Count >= 2);
    Assert.All(star, he => Assert.Equal(v0, he.Origin));
}
```

- [ ] **Step 2: Run tests to verify they fail**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: traversal tests FAIL with `NotImplementedException`.

- [ ] **Step 3: Implement traversal methods in HalfEdgeMesh**

Replace the stubs in `HalfEdgeMesh.cs`:

```csharp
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
    do
    {
        yield return current;
        if (current.Twin is null) yield break;
        current = current.Twin.Next;
    } while (current != start);
}
```

- [ ] **Step 4: Run all tests**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs
git commit -m "feat: implement HalfEdgeMesh traversal methods"
```

---

## Task 6: HalfEdgeMesh — RemoveVertex + RemoveFace

**Files:**
- Modify: `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs`
- Modify: `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs`

- [ ] **Step 1: Add failing removal tests**

Add to `HalfEdgeMeshTests.cs`:

```csharp
[Fact]
public void RemoveFace_SingleTriangle_FaceIsGone()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(Vector3.Zero);
    var v1 = mesh.AddVertex(Vector3.UnitX);
    var v2 = mesh.AddVertex(Vector3.UnitY);
    var face = mesh.AddFace(v0, v1, v2);

    mesh.RemoveFace(face);

    Assert.Empty(mesh.Faces);
}

[Fact]
public void RemoveFace_HalfEdgesBecomesBoundary()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(Vector3.Zero);
    var v1 = mesh.AddVertex(Vector3.UnitX);
    var v2 = mesh.AddVertex(Vector3.UnitY);
    var face = mesh.AddFace(v0, v1, v2);
    var he = face.HalfEdge;

    mesh.RemoveFace(face);

    Assert.Null(he.Face);
    Assert.Null(he.Next.Face);
    Assert.Null(he.Next.Next.Face);
}

[Fact]
public void RemoveVertex_RemovesVertexAndAdjacentFaces()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(Vector3.Zero);
    var v1 = mesh.AddVertex(Vector3.UnitX);
    var v2 = mesh.AddVertex(Vector3.UnitY);
    mesh.AddFace(v0, v1, v2);

    mesh.RemoveVertex(v0);

    Assert.DoesNotContain(v0, mesh.Vertices);
    Assert.Empty(mesh.Faces);
}
```

- [ ] **Step 2: Run tests to verify they fail**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: removal tests FAIL with `NotImplementedException`.

- [ ] **Step 3: Implement RemoveFace and RemoveVertex**

Replace the stubs in `HalfEdgeMesh.cs`:

```csharp
public void RemoveFace(IFace f)
{
    foreach (var he in GetFaceLoop(f).ToList())
        ((GeometryHalfEdge)he).Face = null;
    _faces.Remove((GeometryFace)f);
}

public void RemoveVertex(IVertex v)
{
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
```

Add `using System.Linq;` at the top of `HalfEdgeMesh.cs` if not already present.

- [ ] **Step 4: Run all tests**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs
git commit -m "feat: implement HalfEdgeMesh RemoveVertex and RemoveFace"
```

---

## Task 7: HalfEdgeMesh — ToVertexArray

**Files:**
- Modify: `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs`
- Modify: `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs`

- [ ] **Step 1: Add failing export tests**

Add to `HalfEdgeMeshTests.cs`:

```csharp
[Fact]
public void ToVertexArray_Triangle_ProducesThreeVertices()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
    var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
    var v2 = mesh.AddVertex(new Vector3(0, 1, 0));
    mesh.AddFace(v0, v1, v2);

    var arr = mesh.ToVertexArray();
    Assert.Equal(3, arr.Length);
}

[Fact]
public void ToVertexArray_Quad_ProducesSixVertices()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
    var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
    var v2 = mesh.AddVertex(new Vector3(1, 1, 0));
    var v3 = mesh.AddVertex(new Vector3(0, 1, 0));
    mesh.AddFace(v0, v1, v2, v3);

    var arr = mesh.ToVertexArray();
    Assert.Equal(6, arr.Length); // fan: (0,1,2) + (0,2,3)
}

[Fact]
public void ToVertexArray_FlatQuad_NormalsPointUp()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
    var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
    var v2 = mesh.AddVertex(new Vector3(1, 0, 1));
    var v3 = mesh.AddVertex(new Vector3(0, 0, 1));
    mesh.AddFace(v0, v1, v2, v3);

    var arr = mesh.ToVertexArray();
    // All normals should point in Y direction (cross of XZ edges = Y)
    foreach (var vert in arr)
        Assert.True(System.Math.Abs(vert.Normal.Y) > 0.9f);
}
```

- [ ] **Step 2: Run tests to verify they fail**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: export tests FAIL with `NotImplementedException`.

- [ ] **Step 3: Implement ToVertexArray**

Replace the stub in `HalfEdgeMesh.cs`:

```csharp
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
```

- [ ] **Step 4: Run all tests**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs
git commit -m "feat: implement HalfEdgeMesh ToVertexArray with fan triangulation"
```

---

## Task 8: HalfEdgeMeshBuilder

**Files:**
- Create: `src/Fluint.Graphics.Base/Geometry/HalfEdgeMeshBuilder.cs`
- Create: `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshBuilderTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
// tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshBuilderTests.cs
using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class HalfEdgeMeshBuilderTests
{
    [Fact]
    public void Build_SingleFace_ProducesCorrectVertexAndFaceCount()
    {
        var mesh = new HalfEdgeMeshBuilder()
            .Vertex(new Vector3(0, 0, 0))
            .Vertex(new Vector3(1, 0, 0))
            .Vertex(new Vector3(0, 1, 0))
            .Face(0, 1, 2)
            .Build();

        Assert.Equal(3, mesh.Vertices.Count);
        Assert.Single(mesh.Faces);
    }

    [Fact]
    public void Build_TwoFacesSharedEdge_ProducesFiveEdges()
    {
        var mesh = new HalfEdgeMeshBuilder()
            .Vertex(new Vector3(0, 0, 0))
            .Vertex(new Vector3(1, 0, 0))
            .Vertex(new Vector3(0, 1, 0))
            .Vertex(new Vector3(1, 1, 0))
            .Face(0, 1, 2)
            .Face(1, 3, 2)
            .Build();

        Assert.Equal(2, mesh.Faces.Count);
        Assert.Equal(5, mesh.Edges.Count); // 3 + 3 - 1 shared = 5
    }

    [Fact]
    public void Build_IsReusable()
    {
        var builder = new HalfEdgeMeshBuilder();
        var m1 = builder.Vertex(Vector3.Zero).Vertex(Vector3.UnitX).Vertex(Vector3.UnitY).Face(0, 1, 2).Build();
        var m2 = builder.Vertex(Vector3.Zero).Vertex(Vector3.UnitX).Vertex(Vector3.UnitY).Face(0, 1, 2).Build();

        Assert.NotSame(m1, m2);
        Assert.Single(m1.Faces);
        Assert.Single(m2.Faces);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: FAIL (`HalfEdgeMeshBuilder` not found).

- [ ] **Step 3: Implement HalfEdgeMeshBuilder**

```csharp
// src/Fluint.Graphics.Base/Geometry/HalfEdgeMeshBuilder.cs
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public class HalfEdgeMeshBuilder : IGeometryMeshBuilder
{
    private readonly List<Vector3> _positions = new();
    private readonly List<int[]> _faceIndices = new();

    public IGeometryMeshBuilder Vertex(Vector3 position)
    {
        _positions.Add(position);
        return this;
    }

    public IGeometryMeshBuilder Face(params int[] vertexIndices)
    {
        _faceIndices.Add(vertexIndices);
        return this;
    }

    public IGeometryMesh Build()
    {
        var mesh = new HalfEdgeMesh();
        var vertices = _positions.Select(p => mesh.AddVertex(p)).ToArray();
        foreach (var face in _faceIndices)
            mesh.AddFace(face.Select(i => vertices[i]).ToArray());
        _positions.Clear();
        _faceIndices.Clear();
        return mesh;
    }
}
```

- [ ] **Step 4: Run all tests**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Graphics.Base/Geometry/HalfEdgeMeshBuilder.cs tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshBuilderTests.cs
git commit -m "feat: implement HalfEdgeMeshBuilder"
```

---

## Task 9: GeometryPrimitives

**Files:**
- Create: `src/Fluint.Graphics.Base/Geometry/GeometryPrimitives.cs`
- Create: `tests/Fluint.Implementation.Geometry.Tests/GeometryPrimitivesTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
// tests/Fluint.Implementation.Geometry.Tests/GeometryPrimitivesTests.cs
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class GeometryPrimitivesTests
{
    private static HalfEdgeMeshBuilder Builder() => new();

    [Fact]
    public void Box_HasEightVerticesAndSixFaces()
    {
        var mesh = GeometryPrimitives.Box(Builder(), Vector3.One);
        Assert.Equal(8, mesh.Vertices.Count);
        Assert.Equal(6, mesh.Faces.Count);
    }

    [Fact]
    public void Cylinder_HasCorrectTopology()
    {
        var mesh = GeometryPrimitives.Cylinder(Builder(), 1f, 1f, 8);
        // 8 top + 8 bottom + 1 cap centre top + 1 cap centre bottom = 18? 
        // Or: 8 side quads, 1 top cap face, 1 bottom cap face, 16 ring vertices
        // Simple version: 2*segments vertices (top ring + bottom ring) = 16
        // Plus 2 centre verts = 18... depends on implementation.
        // Just check it has faces and edges.
        Assert.True(mesh.Faces.Count >= 3);
        Assert.True(mesh.Vertices.Count >= 6);
    }

    [Fact]
    public void Box_ToVertexArray_HasCorrectTriangleCount()
    {
        var mesh = GeometryPrimitives.Box(Builder(), Vector3.One);
        // 6 quad faces * 2 triangles each * 3 verts = 36
        Assert.Equal(36, mesh.ToVertexArray().Length);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: FAIL (`GeometryPrimitives` not found).

- [ ] **Step 3: Implement GeometryPrimitives**

```csharp
// src/Fluint.Graphics.Base/Geometry/GeometryPrimitives.cs
using System;
using Fluint.Layer.Editor.Tools.Sketching;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Geometry;

public static class GeometryPrimitives
{
    public static IGeometryMesh Box(IGeometryMeshBuilder b, Vector3 size)
    {
        var hx = size.X / 2f;
        var hy = size.Y / 2f;
        var hz = size.Z / 2f;

        return b
            .Vertex(new Vector3(-hx, -hy, -hz))  // 0
            .Vertex(new Vector3( hx, -hy, -hz))  // 1
            .Vertex(new Vector3( hx, -hy,  hz))  // 2
            .Vertex(new Vector3(-hx, -hy,  hz))  // 3
            .Vertex(new Vector3(-hx,  hy, -hz))  // 4
            .Vertex(new Vector3( hx,  hy, -hz))  // 5
            .Vertex(new Vector3( hx,  hy,  hz))  // 6
            .Vertex(new Vector3(-hx,  hy,  hz))  // 7
            .Face(0, 3, 2, 1)  // bottom
            .Face(4, 5, 6, 7)  // top
            .Face(0, 1, 5, 4)  // front
            .Face(2, 3, 7, 6)  // back
            .Face(0, 4, 7, 3)  // left
            .Face(1, 2, 6, 5)  // right
            .Build();
    }

    public static IGeometryMesh Cylinder(IGeometryMeshBuilder b, float radius, float height, int segments)
    {
        var half = height / 2f;
        for (var i = 0; i < segments; i++)
        {
            var angle = 2f * MathF.PI * i / segments;
            b.Vertex(new Vector3(MathF.Cos(angle) * radius, -half, MathF.Sin(angle) * radius));
        }
        for (var i = 0; i < segments; i++)
        {
            var angle = 2f * MathF.PI * i / segments;
            b.Vertex(new Vector3(MathF.Cos(angle) * radius, half, MathF.Sin(angle) * radius));
        }

        // Side quads
        for (var i = 0; i < segments; i++)
        {
            var next = (i + 1) % segments;
            b.Face(i, next, segments + next, segments + i);
        }

        // Bottom cap (fan from vertex 0)
        for (var i = 1; i < segments - 1; i++)
            b.Face(0, i + 1, i);

        // Top cap (fan from vertex segments)
        for (var i = 1; i < segments - 1; i++)
            b.Face(segments, segments + i, segments + i + 1);

        return b.Build();
    }

    public static IGeometryMesh Sphere(IGeometryMeshBuilder b, float radius, int segments)
    {
        var rings = segments / 2;

        for (var r = 0; r <= rings; r++)
        {
            var phi = MathF.PI * r / rings;
            for (var s = 0; s < segments; s++)
            {
                var theta = 2f * MathF.PI * s / segments;
                b.Vertex(new Vector3(
                    radius * MathF.Sin(phi) * MathF.Cos(theta),
                    radius * MathF.Cos(phi),
                    radius * MathF.Sin(phi) * MathF.Sin(theta)));
            }
        }

        for (var r = 0; r < rings; r++)
        {
            for (var s = 0; s < segments; s++)
            {
                var next = (s + 1) % segments;
                b.Face(
                    r * segments + s,
                    r * segments + next,
                    (r + 1) * segments + next,
                    (r + 1) * segments + s);
            }
        }

        return b.Build();
    }

    public static IGeometryMesh FromSketch(IGeometryMeshBuilder b, ISketch sketch, float depth)
    {
        var verts = sketch.Vertices;
        var half = depth / 2f;

        for (var i = 0; i < verts.Length; i += 2)
            b.Vertex(verts[i] - new Vector3(0, 0, half));
        for (var i = 0; i < verts.Length; i += 2)
            b.Vertex(verts[i] + new Vector3(0, 0, half));

        var n = verts.Length / 2;
        // Side quads
        for (var i = 0; i < n; i++)
        {
            var next = (i + 1) % n;
            b.Face(i, next, n + next, n + i);
        }

        // Bottom cap
        for (var i = 1; i < n - 1; i++)
            b.Face(0, i + 1, i);

        // Top cap
        for (var i = 1; i < n - 1; i++)
            b.Face(n, n + i, n + i + 1);

        return b.Build();
    }
}
```

- [ ] **Step 4: Run all tests**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Graphics.Base/Geometry/GeometryPrimitives.cs tests/Fluint.Implementation.Geometry.Tests/GeometryPrimitivesTests.cs
git commit -m "feat: implement GeometryPrimitives (Box, Cylinder, Sphere, FromSketch)"
```

---

## Task 10: GeometrySystem

**Files:**
- Create: `src/Fluint.Editor.Base/Geometry/GeometrySystem.cs`

- [ ] **Step 1: Implement GeometrySystem**

```csharp
// src/Fluint.Editor.Base/Geometry/GeometrySystem.cs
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

    public void Register(IGeometryMesh component) => _meshes.Add(component);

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
```

- [ ] **Step 2: Build to verify no compiler errors**

```bash
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: build succeeds with 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Editor.Base/Geometry/GeometrySystem.cs
git commit -m "feat: implement GeometrySystem with vertex/edge/face picking"
```

---

## Task 11: GeometryRenderer

**Files:**
- Create: `src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs`

The renderer extends `LineRenderer` (same pattern as `GizmoRenderer`). It renders all mesh edges as lines. Selected edges are yellow; selected vertices appear as small cube gizmos via the existing `IGizmoProvider` (the renderer only handles edge wireframe; vertex/face selection visualization goes through gizmos in `EditTool`).

- [ ] **Step 1: Implement GeometryRenderer**

```csharp
// src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs
using System;
using System.Collections.Generic;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

public class GeometryRenderer : LineRenderer, IGeometryRenderer
{
    private readonly IGeometrySystem _system;
    private static readonly Vector4 DefaultColor = (Vector4)Color.DimGray;
    private static readonly Vector4 SelectedColor = (Vector4)Color.Yellow;

    public GeometryRenderer(IGraphicsFactory graphicsFactory, IGeometrySystem system)
        : base(graphicsFactory, "Geometry")
    {
        _system = system;
    }

    public new void PreRender()
    {
        var list = new List<PositionWidthColorVertex>();

        foreach (var mesh in _system.Meshes)
        {
            foreach (var edge in mesh.Edges)
            {
                var a = edge.HalfEdge.Origin.Position;
                var b = edge.HalfEdge.Twin?.Origin.Position ?? a;
                var color = edge.Selected ? SelectedColor : DefaultColor;
                list.Add(new PositionWidthColorVertex(a, 1f, color));
                list.Add(new PositionWidthColorVertex(b, 1f, color));
            }
        }

        var len = Math.Min(list.Count, MaxVertices);
        var arr = list.ToArray();
        Array.Copy(arr, BufferObject.Vertex, len);

        base.PreRender();
    }
}
```

- [ ] **Step 2: Build to verify no compiler errors**

```bash
dotnet build src/Fluint.Graphics.Base/Fluint.Graphics.Base.csproj
```
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs
git commit -m "feat: implement GeometryRenderer wireframe via LineRenderer"
```

---

## Task 12: Pipeline integration

**Files:**
- Modify: `src/Fluint.Editor.Base/ViewportRenderer.cs`

- [ ] **Step 1: Add GeometryRenderer to the pipeline**

In `ViewportRenderer.cs`, after the existing `var gizmoRenderer = ...` block, add:

```csharp
var geometryRenderer = packet.CreateScoped<IGeometryRenderer>();
geometryRenderer.Viewport = _viewport;
Pipeline.Renderers.Add(geometryRenderer);   // before gizmo renderer
```

Add the using at the top of the file if not already present:
```csharp
using Fluint.Layer.Graphics.Renderers;
```

The final renderer order in `ViewportRenderer` should be:
1. `gridRenderer`
2. `sketchRenderer`
3. `geometryRenderer`   ← new
4. `gizmoRenderer`
5. `debugRenderer`

- [ ] **Step 2: Build the full solution**

```bash
dotnet build /Users/yaman/Developer/Fluint/Fluint.sln
```
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Editor.Base/ViewportRenderer.cs
git commit -m "feat: add GeometryRenderer to viewport rendering pipeline"
```

---

## Task 13: EditTool

**Files:**
- Create: `src/Fluint.Editor.Base/Tools/EditTool.cs`

The `EditTool` maps mouse input to selection and drag operations. On click it picks the nearest element (in the active `SelectionMode`) and toggles its `Selected` flag. On drag it moves selected vertices. It rebuilds gizmo handles each tick from the current selection.

- [ ] **Step 1: Implement EditTool**

```csharp
// src/Fluint.Editor.Base/Tools/EditTool.cs
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Gizmos;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

[Tool("Edit Tool", "./assets/tools/edit_tool_48px.png")]
public class EditTool : ITool
{
    private readonly IGeometrySystem _system;
    private readonly IGizmoProvider _gizmoProvider;
    private readonly ModulePacket _packet;

    private Vector3 _dragStart;
    private bool _isDragging;
    private readonly List<IGizmo> _ownedGizmos = new();

    public EditTool(ModulePacket packet)
    {
        _packet = packet;
        _system = packet.GetSingleton<IGeometrySystem>();
        _gizmoProvider = packet.GetSingleton<IGizmoProvider>();
    }

    public void Begin(IViewportContext context)
    {
        context.OnTick += OnTick;
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext { Focused: true } context) return;
        if (context.BindingsManager.GetState("MOVE_CAMERA") == InputState.Repeat) return;

        var ray = GetPickRay(context);

        if (context.InputManager.StartDragging(MouseButton.Button1))
        {
            TrySelect(ray, context.InputManager.IsKeyPressed(Key.LeftShift));
            _dragStart = GetWorldPoint(ray, context.Camera);
            _isDragging = true;
        }
        else if (context.InputManager.IsDragging(MouseButton.Button1) && _isDragging)
        {
            var current = GetWorldPoint(ray, context.Camera);
            var delta = current - _dragStart;
            MoveSelected(delta);
            _dragStart = current;
        }
        else if (context.InputManager.StopDragging(MouseButton.Button1))
        {
            _isDragging = false;
        }

        RebuildGizmos();
    }

    private void TrySelect(Ray ray, bool additive)
    {
        if (!additive)
            ClearSelection();

        switch (_system.SelectionMode)
        {
            case SelectionMode.Vertex when _system.Pick(ray, out var v):
                v.Selected = !v.Selected;
                break;
            case SelectionMode.Edge when _system.Pick(ray, out var edge):
                edge.Selected = !edge.Selected;
                break;
            case SelectionMode.Face when _system.Pick(ray, out var face):
                face.Selected = !face.Selected;
                break;
        }
    }

    private void ClearSelection()
    {
        foreach (var mesh in _system.Meshes)
        {
            foreach (var v in mesh.Vertices) v.Selected = false;
            foreach (var e in mesh.Edges) e.Selected = false;
            foreach (var f in mesh.Faces) f.Selected = false;
        }
    }

    private void MoveSelected(Vector3 delta)
    {
        if (delta == Vector3.Zero) return;

        var movedVertices = new HashSet<IVertex>();
        foreach (var mesh in _system.Meshes)
        {
            foreach (var v in mesh.Vertices.Where(v => v.Selected))
                movedVertices.Add(v);

            if (_system.SelectionMode == SelectionMode.Edge)
                foreach (var edge in mesh.Edges.Where(e => e.Selected))
                {
                    movedVertices.Add(edge.HalfEdge.Origin);
                    if (edge.HalfEdge.Twin != null)
                        movedVertices.Add(edge.HalfEdge.Twin.Origin);
                }

            if (_system.SelectionMode == SelectionMode.Face)
                foreach (var face in mesh.Faces.Where(f => f.Selected))
                    foreach (var v in mesh.GetFaceVertices(face))
                        movedVertices.Add(v);
        }

        foreach (var v in movedVertices)
            v.Position += delta;
    }

    private void RebuildGizmos()
    {
        foreach (var g in _ownedGizmos)
            _gizmoProvider.Gizmos.Remove(g);
        _ownedGizmos.Clear();

        foreach (var mesh in _system.Meshes)
        {
            foreach (var v in mesh.Vertices.Where(v => v.Selected))
            {
                var cube = _packet.CreateScoped<IGizmoCube>();
                cube.Box = new OrientedBoundingBox(v.Position - Vector3.One * 0.05f, v.Position + Vector3.One * 0.05f);
                cube.Color = Color.Orange;
                _gizmoProvider.Gizmos.Add(cube);
                _ownedGizmos.Add(cube);
            }

            foreach (var f in mesh.Faces.Where(f => f.Selected))
            {
                var faceVerts = mesh.GetFaceVertices(f).ToList();
                var centroid = faceVerts.Aggregate(Vector3.Zero, (acc, v) => acc + v.Position) / faceVerts.Count;
                var cube = _packet.CreateScoped<IGizmoCube>();
                cube.Box = new OrientedBoundingBox(centroid - Vector3.One * 0.05f, centroid + Vector3.One * 0.05f);
                cube.Color = Color.CornflowerBlue;
                _gizmoProvider.Gizmos.Add(cube);
                _ownedGizmos.Add(cube);
            }
        }
    }

    private static Ray GetPickRay(IViewportContext context)
    {
        var mouse = new Vector2(
            context.InputManager.MouseLocation.X - context.Location.X,
            context.InputManager.MouseLocation.Y - context.Location.Y);

        return Ray.GetPickRay(
            (int)mouse.X,
            context.Viewport.Height - (int)mouse.Y,
            context.Camera.Viewport,
            context.Camera.GetViewMatrix(),
            context.Camera.GetProjectionMatrix());
    }

    private static Vector3 GetWorldPoint(Ray ray, ICamera camera)
    {
        var plane = new Plane(Vector3.Zero, Vector3.Up);
        Collision.RayIntersectsPlane(ref ray, ref plane, out Vector3 point);
        return point;
    }
}

```

> **Note:** `IGizmoProvider.Gizmos` uses `List<IGizmo>` — confirm `RemoveAll` is available. If `Gizmos` is `IReadOnlyList`, change `GizmoProvider` to expose a `Remove` method or change the property to `List<IGizmo>` (it already is in the current implementation).

- [ ] **Step 2: Build**

```bash
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Editor.Base/Tools/EditTool.cs
git commit -m "feat: implement EditTool with select and drag for vertex/edge/face"
```

---

## Task 14: Assimp integration

**Files:**
- Modify: `src/Fluint.IO.Base/AssimpImporter.cs`

- [ ] **Step 1: Add ImportGeometry to AssimpImporter**

Add a new method alongside the existing `Import()` method in `AssimpImporter.cs`:

```csharp
public IGeometryMesh[] ImportGeometry(string fileName)
{
    var results = new List<IGeometryMesh>();
    var context = new AssimpContext();
    var scene = context.ImportFile(fileName);

    foreach (var mesh in scene.Meshes)
    {
        var builder = new HalfEdgeMeshBuilder();

        foreach (var v in mesh.Vertices)
            builder.Vertex(new Vector3(v.X, v.Y, v.Z));

        foreach (var face in mesh.Faces)
            builder.Face(face.Indices.ToArray());

        results.Add(builder.Build());
    }

    return results.ToArray();
}
```

Add the required usings at the top of `AssimpImporter.cs`:
```csharp
using Fluint.Graphics.Base.Geometry;
using Fluint.Layer.Graphics.Geometry;
```

- [ ] **Step 2: Build**

```bash
dotnet build src/Fluint.IO.Base/Fluint.IO.Base.csproj
```
Expected: 0 errors.

- [ ] **Step 3: Run full test suite**

```bash
dotnet test tests/Fluint.Implementation.Geometry.Tests/ -v minimal
```
Expected: all tests PASS.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.IO.Base/AssimpImporter.cs
git commit -m "feat: add ImportGeometry to AssimpImporter for half-edge mesh import"
```
