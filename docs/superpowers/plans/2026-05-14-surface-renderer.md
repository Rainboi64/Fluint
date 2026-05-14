# Surface Renderer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a Blinn-Phong surface renderer that renders solid mesh faces with a independently toggleable wireframe overlay and per-mesh flat/smooth shading.

**Architecture:** `MeshRenderer` is a new `IRenderer` placed before `GeometryRenderer` in the pipeline. It reads `IGeometrySystem.Meshes`, triangulates half-edge faces into `IVertexBuffer` / `IIndexBuffer` GPU objects, and renders with a Blinn-Phong GLSL shader. Dirty tracking via a `Version` counter on `IGeometryMesh` prevents re-uploading unchanged meshes each frame.

**Tech Stack:** C# / .NET 6, OpenGL 4.6 (GL33 fallback), GLSL, `IGraphicsFactory` / `ICommandList` / `IVertexBuffer` / `IIndexBuffer`, `PositionNormalVertex` vertex format.

---

### Task 1: Fix IndexBuffer bug + add PositionNormal vertex type

**Files:**
- Modify: `src/Fluint.Layer/Graphics/API/VertexType.cs`
- Modify: `src/Fluint.Graphics.API.GL46/GL46GraphicsFactory.cs`
- Modify: `src/Fluint.Graphics.API.GL33/GL33GraphicsFactory.cs`
- Modify: `src/Fluint.Graphics.API.GL46/GL46IndexBuffer.cs`
- Modify: `src/Fluint.Graphics.API.GL33/GL33IndexBuffer.cs`

- [ ] **Step 1: Write a failing test for CreateIndexBuffer**

In `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs`, add a standalone test that verifies index buffers can be created without throwing. But since the test project does not reference GL46 directly, skip this test — the bug will be caught when the renderer first runs. Move directly to fixing.

- [ ] **Step 2: Fix GL46IndexBuffer.Create bug**

In `src/Fluint.Graphics.API.GL46/GL46IndexBuffer.cs` line 35, change `||` to `&&`:

```csharp
// Before:
if (typeof(T) != typeof(ushort) || typeof(T) != typeof(uint))

// After:
if (typeof(T) != typeof(ushort) && typeof(T) != typeof(uint))
```

- [ ] **Step 3: Fix GL33IndexBuffer.Create bug**

In `src/Fluint.Graphics.API.GL33/GL33IndexBuffer.cs`, same fix:

```csharp
// Before:
if (typeof(T) != typeof(ushort) || typeof(T) != typeof(uint))

// After:
if (typeof(T) != typeof(ushort) && typeof(T) != typeof(uint))
```

- [ ] **Step 4: Add PositionNormal to VertexType enum**

In `src/Fluint.Layer/Graphics/API/VertexType.cs`:

```csharp
public enum VertexType
{
    Unknown,
    Position,
    PositionColor,
    PositionNormal,
    PositionTexture,
    PositionTextureNormalTangent
}
```

- [ ] **Step 5: Handle PositionNormal in GL46GraphicsFactory**

In `src/Fluint.Graphics.API.GL46/GL46GraphicsFactory.cs`, find the `CreateInputLayout` switch and add a case after `PositionColor`:

```csharp
case VertexType.PositionNormal:
    attributes.Add(new GLVertexAttribute("i_position", 0, VertexAttribType.Float, 3, 0));
    attributes.Add(new GLVertexAttribute("i_normal",   1, VertexAttribType.Float, 3, 12));
    break;
```

- [ ] **Step 6: Handle PositionNormal in GL33GraphicsFactory**

Same addition in `src/Fluint.Graphics.API.GL33/GL33GraphicsFactory.cs`:

```csharp
case VertexType.PositionNormal:
    attributes.Add(new GLVertexAttribute("i_position", 0, VertexAttribType.Float, 3, 0));
    attributes.Add(new GLVertexAttribute("i_normal",   1, VertexAttribType.Float, 3, 12));
    break;
```

- [ ] **Step 7: Build to verify**

```bash
cd /Users/yaman/Developer/Fluint && dotnet build Fluint.sln -c Release --nologo -v q 2>&1 | tail -5
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 8: Commit**

```bash
git add src/Fluint.Layer/Graphics/API/VertexType.cs \
        src/Fluint.Graphics.API.GL46/GL46IndexBuffer.cs \
        src/Fluint.Graphics.API.GL46/GL46GraphicsFactory.cs \
        src/Fluint.Graphics.API.GL33/GL33IndexBuffer.cs \
        src/Fluint.Graphics.API.GL33/GL33GraphicsFactory.cs
git commit -m "fix: IndexBuffer Create condition bug; add PositionNormal vertex type"
```

---

### Task 2: Data model — ShadingMode enum, IGeometryMesh additions, HalfEdgeMesh implementation

**Files:**
- Create: `src/Fluint.Layer/Graphics/Geometry/ShadingMode.cs`
- Modify: `src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs`
- Modify: `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs`

- [ ] **Step 1: Write failing tests for Version and ShadingMode**

Add to `tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs`:

```csharp
[Fact]
public void Version_StartsAtZero()
{
    var mesh = new HalfEdgeMesh();
    Assert.Equal(0, mesh.Version);
}

[Fact]
public void VersionIncrements_OnAddVertex()
{
    var mesh = new HalfEdgeMesh();
    var before = mesh.Version;
    mesh.AddVertex(Vector3.Zero);
    Assert.Equal(before + 1, mesh.Version);
}

[Fact]
public void VersionIncrements_OnAddFace()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(Vector3.Zero);
    var v1 = mesh.AddVertex(Vector3.UnitX);
    var v2 = mesh.AddVertex(Vector3.UnitY);
    var before = mesh.Version;
    mesh.AddFace(v0, v1, v2);
    Assert.Equal(before + 1, mesh.Version);
}

[Fact]
public void VersionIncrements_OnRemoveVertex()
{
    var mesh = new HalfEdgeMesh();
    var v0 = mesh.AddVertex(Vector3.Zero);
    var v1 = mesh.AddVertex(Vector3.UnitX);
    var v2 = mesh.AddVertex(Vector3.UnitY);
    mesh.AddFace(v0, v1, v2);
    var before = mesh.Version;
    mesh.RemoveVertex(v0);
    Assert.True(mesh.Version > before);
}

[Fact]
public void ShadingMode_DefaultIsFlat()
{
    var mesh = new HalfEdgeMesh();
    Assert.Equal(ShadingMode.Flat, mesh.ShadingMode);
}

[Fact]
public void BaseColor_DefaultIsGray()
{
    var mesh = new HalfEdgeMesh();
    Assert.Equal(new Vector4(0.7f, 0.7f, 0.7f, 1.0f), mesh.BaseColor);
}
```

- [ ] **Step 2: Run tests to verify they fail**

```bash
cd /Users/yaman/Developer/Fluint && dotnet test tests/Fluint.Implementation.Geometry.Tests/ --nologo -v q 2>&1 | tail -10
```

Expected: compile error — `ShadingMode`, `Version`, `BaseColor` not defined.

- [ ] **Step 3: Create ShadingMode enum**

Create `src/Fluint.Layer/Graphics/Geometry/ShadingMode.cs`:

```csharp
namespace Fluint.Layer.Graphics.Geometry;

public enum ShadingMode { Flat, Smooth }
```

- [ ] **Step 4: Add properties to IGeometryMesh**

In `src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs`, add after `IReadOnlyList<IFace> Faces { get; }`:

```csharp
ShadingMode ShadingMode { get; set; }
Vector4     BaseColor   { get; set; }
int         Version     { get; }
```

The file becomes:

```csharp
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

- [ ] **Step 5: Implement in HalfEdgeMesh**

In `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs`:

Add field and properties after the existing list fields:

```csharp
private int _version;

public ShadingMode ShadingMode { get; set; } = ShadingMode.Flat;
public Vector4     BaseColor   { get; set; } = new Vector4(0.7f, 0.7f, 0.7f, 1.0f);
public int         Version     => _version;
```

Increment `_version` in the four mutation methods:

In `AddVertex`:
```csharp
public IVertex AddVertex(Vector3 position)
{
    _version++;
    var v = new GeometryVertex { Position = position };
    _vertices.Add(v);
    return v;
}
```

In `AddFace`, add `_version++;` as the first line:
```csharp
public IFace AddFace(params IVertex[] vertices)
{
    _version++;
    // ... rest of existing code unchanged
```

In `RemoveFace`, add `_version++;` as the first line:
```csharp
public void RemoveFace(IFace f)
{
    _version++;
    // ... rest of existing code unchanged
```

In `RemoveVertex`, add `_version++;` as the first line:
```csharp
public void RemoveVertex(IVertex v)
{
    _version++;
    // ... rest of existing code unchanged
```

- [ ] **Step 6: Run tests**

```bash
cd /Users/yaman/Developer/Fluint && dotnet test tests/Fluint.Implementation.Geometry.Tests/ --nologo -v q 2>&1 | tail -15
```

Expected: All tests pass. Note that `VersionIncrements_OnRemoveVertex` will see version incremented by multiple calls (RemoveVertex calls RemoveFace which also increments), so the test checks `mesh.Version > before` rather than `before + 1`.

- [ ] **Step 7: Commit**

```bash
git add src/Fluint.Layer/Graphics/Geometry/ShadingMode.cs \
        src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs \
        src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs \
        tests/Fluint.Implementation.Geometry.Tests/HalfEdgeMeshTests.cs
git commit -m "feat: add ShadingMode, BaseColor, Version to IGeometryMesh"
```

---

### Task 3: IGeometrySystem additions + GeometrySystem implementation

**Files:**
- Modify: `src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs`
- Modify: `src/Fluint.Editor.Base/Geometry/GeometrySystem.cs`

- [ ] **Step 1: Add RenderSurfaces and RenderWireframe to IGeometrySystem**

In `src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs`, add after `SelectionMode SelectionMode { get; set; }`:

```csharp
bool RenderSurfaces  { get; set; }
bool RenderWireframe { get; set; }
```

Full interface:

```csharp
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
```

- [ ] **Step 2: Implement in GeometrySystem**

In `src/Fluint.Editor.Base/Geometry/GeometrySystem.cs`, add after `public SelectionMode SelectionMode { get; set; } = SelectionMode.Vertex;`:

```csharp
public bool RenderSurfaces  { get; set; } = true;
public bool RenderWireframe { get; set; } = true;
```

- [ ] **Step 3: Build**

```bash
cd /Users/yaman/Developer/Fluint && dotnet build Fluint.sln -c Release --nologo -v q 2>&1 | tail -5
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs \
        src/Fluint.Editor.Base/Geometry/GeometrySystem.cs
git commit -m "feat: add RenderSurfaces and RenderWireframe to IGeometrySystem"
```

---

### Task 4: Mesh shaders (GL46 and GL33)

**Files:**
- Create: `src/Fluint.Graphics.API.GL46/shaders/mesh.vert.glsl`
- Create: `src/Fluint.Graphics.API.GL46/shaders/mesh.frag.glsl`
- Create: `src/Fluint.Graphics.API.GL33/shaders/mesh.vert33.glsl`
- Create: `src/Fluint.Graphics.API.GL33/shaders/mesh.frag33.glsl`
- Modify: `src/Fluint.Graphics.API.GL46/Fluint.Graphics.API.GL46.csproj`
- Modify: `src/Fluint.Graphics.API.GL33/Fluint.Graphics.API.GL33.csproj`

- [ ] **Step 1: Create GL46 vertex shader**

Create `src/Fluint.Graphics.API.GL46/shaders/mesh.vert.glsl`:

```glsl
#version 410 core

out gl_PerVertex
{
    vec4 gl_Position;
};

layout(location = 0) in vec3 i_position;
layout(location = 1) in vec3 i_normal;

layout(std140, binding = 0) uniform MeshConstants {
    mat4  model;
    mat4  view;
    mat4  projection;
    vec3  light_dir;
    float ambient;
    vec4  light_color;
    vec4  base_color;
    vec3  view_pos;
    float _pad;
};

out vec3 fs_normal;
out vec3 fs_world_pos;
out vec4 fs_base_color;

void main() {
    vec4 world_pos = transpose(model) * vec4(i_position, 1.0);
    fs_world_pos   = world_pos.xyz;
    fs_normal      = normalize(mat3(transpose(inverse(transpose(model)))) * i_normal);
    fs_base_color  = base_color;

    gl_Position    = transpose(projection) * transpose(view) * world_pos;
    gl_Position.z += 0.0002 * gl_Position.w;
}
```

- [ ] **Step 2: Create GL46 fragment shader**

Create `src/Fluint.Graphics.API.GL46/shaders/mesh.frag.glsl`:

```glsl
#version 410 core

in vec3 fs_normal;
in vec3 fs_world_pos;
in vec4 fs_base_color;

layout(std140, binding = 0) uniform MeshConstants {
    mat4  model;
    mat4  view;
    mat4  projection;
    vec3  light_dir;
    float ambient;
    vec4  light_color;
    vec4  base_color;
    vec3  view_pos;
    float _pad;
};

out vec4 out_color;

void main() {
    vec3  n        = normalize(fs_normal);
    float diff     = max(dot(n, light_dir), 0.0);

    vec3  view_dir = normalize(view_pos - fs_world_pos);
    vec3  halfway  = normalize(light_dir + view_dir);
    float spec     = pow(max(dot(n, halfway), 0.0), 32.0);

    vec3  lit      = fs_base_color.rgb * (ambient + diff) + vec3(spec * 0.3);
    out_color      = vec4(lit, fs_base_color.a);
}
```

- [ ] **Step 3: Create GL33 vertex shader**

Create `src/Fluint.Graphics.API.GL33/shaders/mesh.vert33.glsl` — identical content to the GL46 version (GL 3.3 is forward-compatible with `#version 410 core`):

```glsl
#version 410 core

out gl_PerVertex
{
    vec4 gl_Position;
};

layout(location = 0) in vec3 i_position;
layout(location = 1) in vec3 i_normal;

layout(std140, binding = 0) uniform MeshConstants {
    mat4  model;
    mat4  view;
    mat4  projection;
    vec3  light_dir;
    float ambient;
    vec4  light_color;
    vec4  base_color;
    vec3  view_pos;
    float _pad;
};

out vec3 fs_normal;
out vec3 fs_world_pos;
out vec4 fs_base_color;

void main() {
    vec4 world_pos = transpose(model) * vec4(i_position, 1.0);
    fs_world_pos   = world_pos.xyz;
    fs_normal      = normalize(mat3(transpose(inverse(transpose(model)))) * i_normal);
    fs_base_color  = base_color;

    gl_Position    = transpose(projection) * transpose(view) * world_pos;
    gl_Position.z += 0.0002 * gl_Position.w;
}
```

- [ ] **Step 4: Create GL33 fragment shader**

Create `src/Fluint.Graphics.API.GL33/shaders/mesh.frag33.glsl` — identical to GL46 version:

```glsl
#version 410 core

in vec3 fs_normal;
in vec3 fs_world_pos;
in vec4 fs_base_color;

layout(std140, binding = 0) uniform MeshConstants {
    mat4  model;
    mat4  view;
    mat4  projection;
    vec3  light_dir;
    float ambient;
    vec4  light_color;
    vec4  base_color;
    vec3  view_pos;
    float _pad;
};

out vec4 out_color;

void main() {
    vec3  n        = normalize(fs_normal);
    float diff     = max(dot(n, light_dir), 0.0);

    vec3  view_dir = normalize(view_pos - fs_world_pos);
    vec3  halfway  = normalize(light_dir + view_dir);
    float spec     = pow(max(dot(n, halfway), 0.0), 32.0);

    vec3  lit      = fs_base_color.rgb * (ambient + diff) + vec3(spec * 0.3);
    out_color      = vec4(lit, fs_base_color.a);
}
```

- [ ] **Step 5: Register shaders in GL46 csproj**

In `src/Fluint.Graphics.API.GL46/Fluint.Graphics.API.GL46.csproj`, add inside the existing `<ItemGroup>` with shader entries:

```xml
<None Update="shaders\mesh.vert.glsl">
    <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
<None Update="shaders\mesh.frag.glsl">
    <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
```

- [ ] **Step 6: Register shaders in GL33 csproj**

In `src/Fluint.Graphics.API.GL33/Fluint.Graphics.API.GL33.csproj`, add inside the existing `<ItemGroup>` with shader entries:

```xml
<None Update="shaders\mesh.vert33.glsl">
    <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
<None Update="shaders\mesh.frag33.glsl">
    <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
```

- [ ] **Step 7: Build**

```bash
cd /Users/yaman/Developer/Fluint && dotnet build Fluint.sln -c Release --nologo -v q 2>&1 | tail -5
```

Expected: Build succeeded with 0 errors, and shader files copied to output.

- [ ] **Step 8: Commit**

```bash
git add src/Fluint.Graphics.API.GL46/shaders/mesh.vert.glsl \
        src/Fluint.Graphics.API.GL46/shaders/mesh.frag.glsl \
        src/Fluint.Graphics.API.GL46/Fluint.Graphics.API.GL46.csproj \
        src/Fluint.Graphics.API.GL33/shaders/mesh.vert33.glsl \
        src/Fluint.Graphics.API.GL33/shaders/mesh.frag33.glsl \
        src/Fluint.Graphics.API.GL33/Fluint.Graphics.API.GL33.csproj
git commit -m "feat: add Blinn-Phong mesh shaders for GL46 and GL33"
```

---

### Task 5: IMeshRenderer interface + MeshRenderer implementation

**Files:**
- Create: `src/Fluint.Layer/Graphics/Renderers/IMeshRenderer.cs`
- Create: `src/Fluint.Graphics.Base/Renderers/MeshRenderer.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/TriangulationTests.cs`

- [ ] **Step 1: Write failing triangulation tests**

Create `tests/Fluint.Implementation.Geometry.Tests/TriangulationTests.cs`:

```csharp
using System.Linq;
using Fluint.Graphics.Base.Geometry;
using Fluint.Graphics.Base.Renderers;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class TriangulationTests
{
    private static HalfEdgeMesh BuildBox()
    {
        var mesh = new HalfEdgeMesh();
        // 8 vertices of a unit box
        var v000 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v100 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v110 = mesh.AddVertex(new Vector3(1, 1, 0));
        var v010 = mesh.AddVertex(new Vector3(0, 1, 0));
        var v001 = mesh.AddVertex(new Vector3(0, 0, 1));
        var v101 = mesh.AddVertex(new Vector3(1, 0, 1));
        var v111 = mesh.AddVertex(new Vector3(1, 1, 1));
        var v011 = mesh.AddVertex(new Vector3(0, 1, 1));
        // 6 quad faces
        mesh.AddFace(v000, v100, v110, v010); // bottom
        mesh.AddFace(v001, v011, v111, v101); // top
        mesh.AddFace(v000, v001, v101, v100); // front
        mesh.AddFace(v010, v110, v111, v011); // back
        mesh.AddFace(v000, v010, v011, v001); // left
        mesh.AddFace(v100, v101, v111, v110); // right
        return mesh;
    }

    [Fact]
    public void FlatTriangulation_QuadFace_EmitsTwoTriangles()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(1, 1, 0));
        var v3 = mesh.AddVertex(new Vector3(0, 1, 0));
        mesh.AddFace(v0, v1, v2, v3);

        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Flat);

        Assert.Equal(6, verts.Length);
    }

    [Fact]
    public void FlatTriangulation_QuadFace_AllNormalsIdentical()
    {
        var mesh = new HalfEdgeMesh();
        var v0 = mesh.AddVertex(new Vector3(0, 0, 0));
        var v1 = mesh.AddVertex(new Vector3(1, 0, 0));
        var v2 = mesh.AddVertex(new Vector3(1, 0, 1));
        var v3 = mesh.AddVertex(new Vector3(0, 0, 1));
        mesh.AddFace(v0, v1, v2, v3);

        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Flat);

        var first = verts[0].Normal;
        Assert.All(verts, v => Assert.Equal(first, v.Normal));
    }

    [Fact]
    public void FlatTriangulation_BoxMesh_EmitsCorrectVertexCount()
    {
        var mesh = BuildBox();
        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Flat);
        // 6 faces × 4 verts per quad → 2 triangles × 3 verts = 6 verts per face → 36
        Assert.Equal(36, verts.Length);
    }

    [Fact]
    public void SmoothTriangulation_BoxMesh_SharedVertices()
    {
        var mesh = BuildBox();
        var (verts, indices) = MeshTriangulator.Triangulate(mesh, ShadingMode.Smooth);
        Assert.Equal(8, verts.Length);
        Assert.Equal(36, indices.Length);
    }

    [Fact]
    public void SmoothNormals_AreNormalized()
    {
        var mesh = BuildBox();
        var (verts, _) = MeshTriangulator.Triangulate(mesh, ShadingMode.Smooth);
        foreach (var v in verts)
            Assert.InRange(v.Normal.Length(), 0.99f, 1.01f);
    }
}
```

- [ ] **Step 2: Run to verify failure**

```bash
cd /Users/yaman/Developer/Fluint && dotnet test tests/Fluint.Implementation.Geometry.Tests/ --nologo -v q 2>&1 | tail -10
```

Expected: compile error — `MeshTriangulator` not defined.

- [ ] **Step 3: Create IMeshRenderer interface**

Create `src/Fluint.Layer/Graphics/Renderers/IMeshRenderer.cs`:

```csharp
using Fluint.Layer.Graphics;

namespace Fluint.Layer.Graphics.Renderers;

[Initialization(InitializationMethod.Scoped)]
public interface IMeshRenderer : IRenderer, IModule
{
    ICamera Camera { get; set; }
}
```

- [ ] **Step 4: Create MeshTriangulator helper**

Create `src/Fluint.Graphics.Base/Renderers/MeshTriangulator.cs`:

```csharp
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

internal static class MeshTriangulator
{
    public static (PositionNormalVertex[] vertices, uint[] indices) Triangulate(
        IGeometryMesh mesh, ShadingMode mode)
    {
        return mode == ShadingMode.Flat
            ? TriangulateFlat(mesh)
            : TriangulateSmooth(mesh);
    }

    private static (PositionNormalVertex[], uint[]) TriangulateFlat(IGeometryMesh mesh)
    {
        var verts = new List<PositionNormalVertex>();

        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;

            var normal = Vector3.Normalize(Vector3.Cross(
                faceVerts[1].Position - faceVerts[0].Position,
                faceVerts[2].Position - faceVerts[0].Position));

            for (var i = 1; i < faceVerts.Length - 1; i++)
            {
                verts.Add(new PositionNormalVertex(faceVerts[0].Position, normal));
                verts.Add(new PositionNormalVertex(faceVerts[i].Position, normal));
                verts.Add(new PositionNormalVertex(faceVerts[i + 1].Position, normal));
            }
        }

        // Sequential indices — vertex buffer is already triangulated
        var indices = new uint[verts.Count];
        for (var i = 0; i < indices.Length; i++) indices[i] = (uint)i;
        return (verts.ToArray(), indices);
    }

    private static (PositionNormalVertex[], uint[]) TriangulateSmooth(IGeometryMesh mesh)
    {
        var vertexList = mesh.Vertices;
        var indexMap = new Dictionary<IVertex, int>(vertexList.Count);
        for (var i = 0; i < vertexList.Count; i++)
            indexMap[vertexList[i]] = i;

        var normals = new Vector3[vertexList.Count];

        // Accumulate face normals into each vertex
        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;

            var n = Vector3.Normalize(Vector3.Cross(
                faceVerts[1].Position - faceVerts[0].Position,
                faceVerts[2].Position - faceVerts[0].Position));

            foreach (var v in faceVerts)
                normals[indexMap[v]] += n;
        }

        for (var i = 0; i < normals.Length; i++)
            normals[i] = Vector3.Normalize(normals[i]);

        var verts = new PositionNormalVertex[vertexList.Count];
        for (var i = 0; i < vertexList.Count; i++)
            verts[i] = new PositionNormalVertex(vertexList[i].Position, normals[i]);

        var indices = new List<uint>();
        foreach (var face in mesh.Faces)
        {
            var faceVerts = mesh.GetFaceVertices(face).ToArray();
            if (faceVerts.Length < 3) continue;
            for (var i = 1; i < faceVerts.Length - 1; i++)
            {
                indices.Add((uint)indexMap[faceVerts[0]]);
                indices.Add((uint)indexMap[faceVerts[i]]);
                indices.Add((uint)indexMap[faceVerts[i + 1]]);
            }
        }

        return (verts, indices.ToArray());
    }
}
```

- [ ] **Step 5: Run triangulation tests**

```bash
cd /Users/yaman/Developer/Fluint && dotnet test tests/Fluint.Implementation.Geometry.Tests/ --nologo -v q 2>&1 | tail -15
```

Expected: All tests pass including the 5 new triangulation tests.

- [ ] **Step 6: Create MeshRenderer**

Create `src/Fluint.Graphics.Base/Renderers/MeshRenderer.cs`:

```csharp
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Graphics.Common;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Graphics.Renderers;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base.Renderers;

public class MeshRenderer : IMeshRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MeshConstants
    {
        public Matrix  Model;
        public Matrix  View;
        public Matrix  Projection;
        public Vector3 LightDir;
        public float   Ambient;
        public Vector4 LightColor;
        public Vector4 BaseColor;
        public Vector3 ViewPos;
        public float   Pad;
    }

    private struct MeshBuffers
    {
        public IVertexBuffer Vertices;
        public IIndexBuffer  Indices;
        public int           IndexCount;
        public int           Version;
    }

    private readonly IGraphicsFactory _factory;
    private readonly IGeometrySystem  _system;

    private ICommandList   _commandList;
    private IPipeline      _pipeline;
    private IConstantBuffer _constants;
    private readonly Dictionary<IGeometryMesh, MeshBuffers> _buffers = new();

    private Shader _vert;
    private Shader _frag;

    public ModelViewProjection WorldView { get; set; }
    public Viewport Viewport { get; set; }
    public ICamera Camera { get; set; }

    public MeshRenderer(IGraphicsFactory factory, IGeometrySystem system)
    {
        _factory = factory;
        _system  = system;
    }

    public void Start()
    {
        _commandList = _factory.CreateCommandList();

        _vert = _factory.CreateShaderFromFile(
            ShaderStage.Vertex,
            "./base/shaders/mesh.vert",
            VertexType.PositionNormal,
            Enumerable.Empty<(string, string)>());

        _frag = _factory.CreateShaderFromFile(
            ShaderStage.Pixel,
            "./base/shaders/mesh.frag",
            VertexType.PositionNormal,
            Enumerable.Empty<(string, string)>());

        var rasterizer = _factory.CreateRasterizerState(
            CullMode.Back, FillMode.Solid,
            isDepthEnabled: true,
            isScissorEnabled: false,
            isMultiSampleEnabled: false,
            isAntialiasedLineEnabled: false);

        _pipeline = _factory.CreatePipeline(
            _vert, _frag,
            _vert.InputLayout,
            null, null, rasterizer,
            Viewport,
            PrimitiveTopology.TriangleList);

        _constants = _factory.CreateConstantBuffer(new MeshConstants());
    }

    public void PreRender()
    {
        if (!_system.RenderSurfaces) return;

        _pipeline.Viewport = Viewport;

        var lightDir = Vector3.Zero;
        var viewPos  = Vector3.Zero;

        if (Camera != null)
        {
            lightDir = Vector3.Normalize(Camera.Right * 0.3f + Camera.Up * 0.7f);
            viewPos  = Camera.Position;
        }

        _commandList.Clear();

        foreach (var mesh in _system.Meshes)
        {
            if (!_buffers.TryGetValue(mesh, out var buf) || buf.Version != mesh.Version)
            {
                buf.Vertices?.Dispose();
                buf.Indices?.Dispose();

                var (verts, indices) = MeshTriangulator.Triangulate(mesh, mesh.ShadingMode);
                buf.Vertices   = _factory.CreateVertexBuffer(verts);
                buf.Indices    = _factory.CreateIndexBuffer(indices);
                buf.IndexCount = indices.Length;
                buf.Version    = mesh.Version;
                _buffers[mesh] = buf;
            }

            var mc = new MeshConstants
            {
                Model      = Matrix.Identity,
                View       = WorldView.View,
                Projection = WorldView.Projection,
                LightDir   = lightDir,
                Ambient    = 0.15f,
                LightColor = Vector4.One,
                BaseColor  = mesh.BaseColor,
                ViewPos    = viewPos,
                Pad        = 0f
            };
            _constants.UpdateBuffer(mc);

            _commandList.Begin("Mesh", _pipeline);
            _commandList.SetConstantBuffer(_constants, BufferScope.Global);
            _commandList.SetVertexBuffer(buf.Vertices);
            _commandList.SetIndexBuffer(buf.Indices);
            _commandList.DrawIndexed(buf.IndexCount, 0, 0);
            _commandList.End();
        }
    }

    public void Render()
    {
        if (!_system.RenderSurfaces) return;
        _commandList.Submit();
    }

    public void PostRender() { }

    public void Dispose()
    {
        foreach (var buf in _buffers.Values)
        {
            buf.Vertices?.Dispose();
            buf.Indices?.Dispose();
        }
        _buffers.Clear();
        _constants?.Dispose();
    }
}
```

- [ ] **Step 7: Build**

```bash
cd /Users/yaman/Developer/Fluint && dotnet build Fluint.sln -c Release --nologo -v q 2>&1 | tail -5
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 8: Commit**

```bash
git add src/Fluint.Layer/Graphics/Renderers/IMeshRenderer.cs \
        src/Fluint.Graphics.Base/Renderers/MeshTriangulator.cs \
        src/Fluint.Graphics.Base/Renderers/MeshRenderer.cs \
        tests/Fluint.Implementation.Geometry.Tests/TriangulationTests.cs
git commit -m "feat: add IMeshRenderer + MeshRenderer with Blinn-Phong + triangulation tests"
```

---

### Task 6: Pipeline integration and GeometryRenderer wireframe toggle

**Files:**
- Modify: `src/Fluint.Editor.Base/ViewportRenderer.cs`
- Modify: `src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs`

- [ ] **Step 1: Add MeshRenderer to ViewportRenderer pipeline**

In `src/Fluint.Editor.Base/ViewportRenderer.cs`, update the constructor.

Add `using Fluint.Layer.Graphics;` to the top if not already present.

In the constructor body, after creating `geometryRenderer` and before adding to the pipeline, create and configure a mesh renderer:

```csharp
var meshRenderer = packet.CreateScoped<IMeshRenderer>();
meshRenderer.Viewport = _viewport;
meshRenderer.Camera = Camera;
```

Change the pipeline setup to insert `meshRenderer` before `geometryRenderer`:

```csharp
Pipeline.Renderers.Add(gridRenderer);
Pipeline.Renderers.Add(sketchRenderer);
Pipeline.Renderers.Add(meshRenderer);
Pipeline.Renderers.Add(geometryRenderer);
Pipeline.Renderers.Add(gizmoRenderer);
Pipeline.Renderers.Add(debugRenderer);
```

The full constructor:

```csharp
public ViewportRenderer(ModulePacket packet)
{
    Camera = packet.CreateScoped<ICamera>();

    Pipeline = packet.CreateScoped<IRenderingPipeline>();
    _commandList = packet.CreateScoped<IGraphicsFactory>().CreateCommandList();

    _viewport = new Layer.Mathematics.Viewport(0, 0, 250, 250);
    Grid = new Grid(new Vector2(0.5f, 0.5f), new Vector2i(64, 64));

    var gridRenderer = packet.CreateScoped<IGridRenderer>();
    gridRenderer.Viewport = _viewport;
    gridRenderer.Grid = Grid;

    var sketchRenderer = packet.CreateScoped<ISketchRenderer>();
    sketchRenderer.Viewport = _viewport;

    var meshRenderer = packet.CreateScoped<IMeshRenderer>();
    meshRenderer.Viewport = _viewport;
    meshRenderer.Camera = Camera;

    var debugRenderer = packet.CreateScoped<IDebugRenderer>();
    debugRenderer.Viewport = _viewport;

    var gizmoRenderer = packet.CreateScoped<IGizmoRenderer>();
    gizmoRenderer.Viewport = _viewport;

    var geometryRenderer = packet.CreateScoped<IGeometryRenderer>();
    geometryRenderer.Viewport = _viewport;

    Pipeline.Renderers.Add(gridRenderer);
    Pipeline.Renderers.Add(sketchRenderer);
    Pipeline.Renderers.Add(meshRenderer);
    Pipeline.Renderers.Add(geometryRenderer);
    Pipeline.Renderers.Add(gizmoRenderer);
    Pipeline.Renderers.Add(debugRenderer);
}
```

- [ ] **Step 2: Add wireframe toggle to GeometryRenderer**

In `src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs`, override `Render()` to skip when wireframe is disabled:

```csharp
public new void Render()
{
    if (!_system.RenderWireframe) return;
    base.Render();
}
```

The full file:

```csharp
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
    private static readonly Vector4 DefaultColor  = (Vector4)Color.DimGray;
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
                var he = edge.HalfEdge;
                var a  = he.Origin.Position;
                var b  = he.Twin?.Origin.Position ?? a;

                var selected = edge.Selected
                    || he.Origin.Selected
                    || (he.Twin?.Origin.Selected ?? false)
                    || (he.Face?.Selected ?? false)
                    || (he.Twin?.Face?.Selected ?? false);

                var color = selected ? SelectedColor : DefaultColor;
                list.Add(new PositionWidthColorVertex(a, 1f, color));
                list.Add(new PositionWidthColorVertex(b, 1f, color));
            }
        }

        VertexCount = Math.Min(list.Count, MaxVertices);
        list.CopyTo(0, BufferObject.Vertex, 0, VertexCount);

        base.PreRender();
    }

    public new void Render()
    {
        if (!_system.RenderWireframe) return;
        base.Render();
    }
}
```

- [ ] **Step 3: Build**

```bash
cd /Users/yaman/Developer/Fluint && dotnet build Fluint.sln -c Release --nologo -v q 2>&1 | tail -5
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Editor.Base/ViewportRenderer.cs \
        src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs
git commit -m "feat: wire MeshRenderer into viewport pipeline; add wireframe toggle to GeometryRenderer"
```

---

### Task 7: Lambdas — render-surfaces, render-wireframe, mesh-color, shading-mode

**Files:**
- Create: `src/Fluint.SDK.Lambdas.Base/RenderMode.cs`
- Create: `src/Fluint.SDK.Lambdas.Base/MeshColor.cs`
- Create: `src/Fluint.SDK.Lambdas.Base/ShadingModeCommand.cs`

- [ ] **Step 1: Create RenderMode.cs**

Create `src/Fluint.SDK.Lambdas.Base/RenderMode.cs`:

```csharp
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

[Module("Render Surfaces", "Toggle surface rendering on or off",
    "render-surfaces <on|off>")]
public class RenderSurfacesCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public RenderSurfacesCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "render-surfaces";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: render-surfaces <on|off>");

        var val = args[0].ToLower();
        if (val is "on" or "true" or "1")       _system.RenderSurfaces = true;
        else if (val is "off" or "false" or "0") _system.RenderSurfaces = false;
        else return LambdaObject.Error($"unknown value '{args[0]}' — use on or off");

        return new LambdaObject($"Render surfaces: {(_system.RenderSurfaces ? "on" : "off")}", LambdaStatus.Success);
    }
}

[Module("Render Wireframe", "Toggle wireframe rendering on or off",
    "render-wireframe <on|off>")]
public class RenderWireframeCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public RenderWireframeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "render-wireframe";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: render-wireframe <on|off>");

        var val = args[0].ToLower();
        if (val is "on" or "true" or "1")       _system.RenderWireframe = true;
        else if (val is "off" or "false" or "0") _system.RenderWireframe = false;
        else return LambdaObject.Error($"unknown value '{args[0]}' — use on or off");

        return new LambdaObject($"Render wireframe: {(_system.RenderWireframe ? "on" : "off")}", LambdaStatus.Success);
    }
}
```

- [ ] **Step 2: Create MeshColor.cs**

Create `src/Fluint.SDK.Lambdas.Base/MeshColor.cs`:

```csharp
using System;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

[Module("Mesh Color", "Set the base color of all meshes",
    "mesh-color <r> <g> <b>")]
public class MeshColorCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public MeshColorCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "mesh-color";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 3)
            return LambdaObject.Error("usage: mesh-color <r> <g> <b>  (values 0–1)");

        if (!float.TryParse(args[0], out var r) ||
            !float.TryParse(args[1], out var g) ||
            !float.TryParse(args[2], out var b))
            return LambdaObject.Error("r, g, b must be float values between 0 and 1");

        var color = new Vector4(r, g, b, 1.0f);
        foreach (var mesh in _system.Meshes)
            mesh.BaseColor = color;

        return new LambdaObject($"Mesh color set to ({r:F2}, {g:F2}, {b:F2})", LambdaStatus.Success);
    }
}
```

- [ ] **Step 3: Create ShadingModeCommand.cs**

Create `src/Fluint.SDK.Lambdas.Base/ShadingModeCommand.cs`:

```csharp
using System;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.SDK;

namespace Fluint.SDK.Lambdas.Base;

[Module("Shading Mode", "Set flat or smooth shading on all meshes",
    "shading-mode <flat|smooth>")]
public class ShadingModeCommand : ILambda
{
    private readonly IGeometrySystem _system;

    public ShadingModeCommand(ModulePacket packet)
    {
        _system = packet.GetSingleton<IGeometrySystem>();
    }

    public string Command => "shading-mode";

    public LambdaObject Run(string[] args)
    {
        if (args.Length < 1)
            return LambdaObject.Error("usage: shading-mode <flat|smooth>");

        var mode = args[0].ToLower() switch
        {
            "flat"   or "f" => ShadingMode.Flat,
            "smooth" or "s" => ShadingMode.Smooth,
            _ => throw new ArgumentException($"unknown mode '{args[0]}' — use flat or smooth")
        };

        foreach (var mesh in _system.Meshes)
            mesh.ShadingMode = mode;

        return new LambdaObject($"Shading mode: {mode}", LambdaStatus.Success);
    }
}
```

- [ ] **Step 4: Build**

```bash
cd /Users/yaman/Developer/Fluint && dotnet build Fluint.sln -c Release --nologo -v q 2>&1 | tail -5
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.SDK.Lambdas.Base/RenderMode.cs \
        src/Fluint.SDK.Lambdas.Base/MeshColor.cs \
        src/Fluint.SDK.Lambdas.Base/ShadingModeCommand.cs
git commit -m "feat: add render-surfaces, render-wireframe, mesh-color, shading-mode lambdas"
```

---

### Task 8: Smoke test

- [ ] **Step 1: Run all tests**

```bash
cd /Users/yaman/Developer/Fluint && dotnet test Fluint.sln --nologo -v q 2>&1 | tail -15
```

Expected: All tests pass.

- [ ] **Step 2: Run the editor**

```bash
cd /Users/yaman/Developer/Fluint && dotnet run --project src/Fluint.Editor.Layout -c Release
```

- [ ] **Step 3: Import a mesh and verify surface rendering**

In the editor console, type:
```
import-geometry /path/to/any.obj
```

Expected: solid shaded surface appears in the viewport on top of the grid.

- [ ] **Step 4: Test lambdas**

```
render-wireframe off    → wireframe disappears, only solid surface visible
render-wireframe on     → wireframe returns
render-surfaces off     → solid surfaces disappear, only wireframe visible
render-surfaces on      → surfaces return
shading-mode smooth     → normals per vertex, softer lighting
shading-mode flat       → flat per-face normals, faceted look
mesh-color 0.2 0.6 1.0  → mesh turns blue
```

- [ ] **Step 5: Final commit if any fixes needed**

```bash
git add -p
git commit -m "fix: smoke test fixes"
```
