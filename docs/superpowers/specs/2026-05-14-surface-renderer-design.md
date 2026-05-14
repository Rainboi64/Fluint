# Surface Renderer Implementation Design

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Add a Blinn-Phong surface renderer to the editor viewport that renders solid mesh faces with independently toggleable wireframe overlay, per-mesh flat/smooth shading, and a camera-relative directional light.

**Architecture:** A new `MeshRenderer` sits before `GeometryRenderer` in the rendering pipeline. It reads from the shared `IGeometrySystem` singleton, triangulates half-edge faces into indexed GPU buffers, and renders with a Blinn-Phong GLSL shader. Both surface and wireframe renderers are independently toggled via `IGeometrySystem.RenderSurfaces` and `IGeometrySystem.RenderWireframe`. Dirty tracking via a `Version` counter on `IGeometryMesh` prevents re-uploading unchanged meshes each frame.

**Tech Stack:** C# / .NET 6, OpenGL 4.6 (GL33 fallback), GLSL, existing `IGraphicsFactory` / `ICommandList` / `IVertexBuffer` / `IIndexBuffer` abstractions, `PositionNormalVertex` vertex format.

---

## Decisions

| Question | Answer |
|---|---|
| Shading model | Blinn-Phong (ambient + diffuse + specular) |
| Wireframe overlay | Always on top, both independently togglable |
| Normals | Switchable flat/smooth per mesh, flat default |
| Light | Camera-relative directional, always above-right of camera |
| Performance | Dirty-flag per mesh (Version counter), rebuild only on change |
| Texture support | Not in scope; vertex format and shader leave room for UV pass |

---

## File Map

### New Files

| Path | Responsibility |
|---|---|
| `src/Fluint.Layer/Graphics/Geometry/ShadingMode.cs` | `enum ShadingMode { Flat, Smooth }` |
| `src/Fluint.Layer/Graphics/Renderers/IMeshRenderer.cs` | Scoped `IRenderer, IModule` interface |
| `src/Fluint.Graphics.Base/Renderers/MeshRenderer.cs` | Triangulation, dirty tracking, Blinn-Phong draw |
| `src/Fluint.Graphics.API.GL46/shaders/mesh.vert.glsl` | MVP transform + depth bias + normal passthrough |
| `src/Fluint.Graphics.API.GL46/shaders/mesh.frag.glsl` | Blinn-Phong lighting |
| `src/Fluint.Graphics.API.GL33/shaders/mesh.vert.glsl` | GL33-compatible variant |
| `src/Fluint.Graphics.API.GL33/shaders/mesh.frag.glsl` | GL33-compatible variant |
| `src/Fluint.SDK.Lambdas.Base/RenderMode.cs` | `render-surfaces` and `render-wireframe` lambdas |
| `src/Fluint.SDK.Lambdas.Base/MeshColor.cs` | `mesh-color <r> <g> <b>` lambda |
| `src/Fluint.SDK.Lambdas.Base/ShadingModeCommand.cs` | `shading-mode flat\|smooth` lambda |

### Modified Files

| Path | Change |
|---|---|
| `src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs` | Add `ShadingMode`, `BaseColor`, `Version` |
| `src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs` | Add `RenderSurfaces`, `RenderWireframe` |
| `src/Fluint.Editor.Base/Geometry/GeometrySystem.cs` | Implement new bool properties |
| `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs` | Implement `Version`, `ShadingMode`, `BaseColor`; increment `Version` in all mutation methods |
| `src/Fluint.Editor.Base/ViewportRenderer.cs` | Add `MeshRenderer` to pipeline before `GeometryRenderer` |
| `src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs` | Skip `Render()` when `!_system.RenderWireframe` |

---

## Rendering Pipeline Order

```
1. GridRenderer
2. MeshRenderer       ← new: solid surfaces with depth bias
3. SketchRenderer
4. GeometryRenderer   ← wireframe on top, skipped when RenderWireframe=false
5. GizmoRenderer
6. DebugRenderer
```

---

## Data Model

### `ShadingMode` enum
```csharp
public enum ShadingMode { Flat, Smooth }
```

### `IGeometryMesh` additions
```csharp
ShadingMode ShadingMode { get; set; }  // default: Flat
Vector4     BaseColor   { get; set; }  // default: (0.7, 0.7, 0.7, 1.0)
int         Version     { get; }       // incremented by every mutation method
```
`Version` starts at 0. Every call to `AddVertex`, `AddFace`, `RemoveVertex`, or `RemoveFace` increments it by 1.

### `IGeometrySystem` additions
```csharp
bool RenderSurfaces  { get; set; }  // default: true
bool RenderWireframe { get; set; }  // default: true
```

### `MeshBuffers` (internal to `MeshRenderer`)
```csharp
struct MeshBuffers {
    IVertexBuffer Vertices;
    IIndexBuffer  Indices;
    int           IndexCount;
    int           Version;   // last uploaded mesh version
}
```
Stored in `Dictionary<IGeometryMesh, MeshBuffers>`. When `mesh.Version != buffers.Version`, buffers are rebuilt from the mesh data.

### Constant buffer (per frame, shared across all mesh draw calls)
```csharp
[StructLayout(LayoutKind.Sequential)]
struct MeshShaderConstants {
    ModelViewProjection WorldView;
    Vector3             LightDirection;   // camera-relative, normalised
    float               AmbientStrength;  // 0.15f
    Vector4             LightColor;       // (1,1,1,1)
    Vector4             BaseColor;        // updated per draw call
    Vector3             ViewPosition;     // camera world position
    float               _pad;
}
```

---

## Triangulation

### Flat shading
Fan-triangulate each face, **duplicating vertices** per triangle so each has its own face normal:
```
face vertices [v0, v1, v2, v3, ...] → triangles (v0,v1,v2), (v0,v2,v3), ...
```
Each triangle emits 3 independent `PositionNormalVertex` entries (no index sharing). Face normal = `normalize(cross(v1-v0, v2-v0))`.

### Smooth shading
Fan-triangulate and **share vertices** via index buffer. Per-vertex normal = average of all adjacent face normals (iterate vertex star via `GetVertexStar`). Emit one `PositionNormalVertex` per unique vertex, then an index list of triangle triples.

---

## Shaders

### `mesh.vert.glsl`
```glsl
#version 460 core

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
};

out vec3 fs_normal;
out vec3 fs_world_pos;
out vec4 fs_base_color;

void main() {
    vec4 world_pos = model * vec4(i_position, 1.0);
    fs_world_pos   = world_pos.xyz;
    fs_normal      = normalize(mat3(transpose(inverse(model))) * i_normal);
    fs_base_color  = base_color;

    gl_Position    = transpose(projection) * transpose(view) * world_pos;
    gl_Position.z += 0.0002 * gl_Position.w;  // depth bias: behind wireframe
}
```
Note: existing shaders transpose matrices before multiplication — this shader follows the same convention.

### `mesh.frag.glsl`
```glsl
#version 460 core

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

GL33 variants replace `#version 460 core` with `#version 330 core` — no other changes needed.

---

## `MeshRenderer` Lifecycle

### `Start()`
- Load `mesh.vert` + `mesh.frag` shaders
- Create pipeline: `TriangleList`, `CullMode.Back`, `FillMode.Solid`, depth enabled
- Create constant buffer with zeroed `MeshShaderConstants`
- Create command list

### `PreRender()`
1. If `!_system.RenderSurfaces` → return early
2. Compute `LightDirection = normalize(Camera.Right * 0.3f + Camera.Up * 0.7f)`
3. Update `WorldView`, `ViewPosition`, `LightDirection` in constants
4. For each mesh in `_system.Meshes`:
   - If no entry in `_buffers` or `mesh.Version != entry.Version` → rebuild buffers
   - (Rebuilding: triangulate per shading mode, upload to GPU, store new version)
5. Rebuild command list with one `DrawIndexed` call per mesh, updating `BaseColor` constant per mesh

### `Render()`
- If `!_system.RenderSurfaces` → return
- Submit command list

### `PostRender()` — empty

---

## `GeometryRenderer` change

In `Render()`, add:
```csharp
public new void Render()
{
    if (!_system.RenderWireframe) return;
    base.Render();
}
```

---

## Lambdas

### `render-surfaces on|off` / `render-wireframe on|off` — `RenderMode.cs`
Two commands in one file. Each sets the corresponding bool on `IGeometrySystem`.

### `mesh-color <r> <g> <b>` — `MeshColor.cs`
Parses three floats (0–1 range), sets `BaseColor` on every registered mesh.
```
mesh-color 0.2 0.6 1.0    → blue tint
```

### `shading-mode flat|smooth` — `ShadingModeCommand.cs`
Sets `ShadingMode` on every registered mesh, which increments `Version` on each, triggering a buffer rebuild next frame.

---

## Testing

Tests live in `tests/Fluint.Implementation.Geometry.Tests/` (existing project).

| Test | Verifies |
|---|---|
| `FlatTriangulation_QuadFace_EmitsTwoTriangles` | A 4-vertex face produces 6 vertices (2 triangles × 3), each with the same face normal |
| `FlatTriangulation_BoxMesh_EmitsCorrectVertexCount` | Box (6 quad faces) → 36 vertices |
| `SmoothTriangulation_BoxMesh_SharedVertices` | Box smooth → 8 unique vertices, 36 indices |
| `SmoothNormals_AreNormalized` | Every smooth normal has length ≈ 1.0 |
| `VersionIncrements_OnAddVertex` | `mesh.Version` increases after `AddVertex` |
| `VersionIncrements_OnAddFace` | `mesh.Version` increases after `AddFace` |
| `VersionIncrements_OnRemoveVertex` | `mesh.Version` increases after `RemoveVertex` |
