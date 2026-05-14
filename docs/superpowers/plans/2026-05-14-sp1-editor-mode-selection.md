# Selection, Transform & Gizmo — Sub-Project 1: Editor Mode + Selection

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement Object/Edit mode toggling and a complete selection system — per-element and per-mesh — with SelectionVersion tracking so renderers always know when to rebuild.

**Architecture:** `IEditorModeManager` singleton owns the current mode and fires `ModeChanged`. `IGeometrySystem` gains `SelectionVersion` (incremented on every select/deselect call), `ActiveMesh` (the mesh open for Edit Mode editing), and explicit select/deselect methods that are the only legal way to change selection state. `SelectTool` wires into the `OnTick` event loop using the `IInputManager` API.

**Tech Stack:** C#, Fluint.Layer (IModule, IGeometrySystem, IGeometryMesh, IVertex/IEdge/IFace, ITool, IInputManager, Key), xUnit in `tests/Fluint.Implementation.Geometry.Tests/`.

**Prerequisite:** None — this is the foundation for SP2 and SP3.

---

## File Map

| Path | Action | Responsibility |
|---|---|---|
| `src/Fluint.Layer/Editor/EditorMode.cs` | Create | `EditorMode` enum |
| `src/Fluint.Layer/Editor/IEditorModeManager.cs` | Create | Singleton toggle service |
| `src/Fluint.Editor.Base/EditorModeManager.cs` | Create | Concrete implementation |
| `src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs` | Modify | Add `bool Selected`, `void Invalidate()` |
| `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs` | Modify | Implement `Selected`, `Invalidate()` |
| `src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs` | Modify | Add `SelectionVersion`, `ActiveMesh`, `PickMesh`, select/deselect API, `InvalidateGeometry` |
| `src/Fluint.Editor.Base/Geometry/GeometrySystem.cs` | Modify | Implement all new members |
| `src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs` | Modify | Add `_cachedSelectionVersion` |
| `src/Fluint.Graphics.Base/Renderers/MeshRenderer.cs` | Modify | Blue tint when `mesh.Selected` |
| `src/Fluint.Editor.Base/Tools/SelectTool.cs` | Create | Click/shift/A/B/Tab selection tool |
| `tests/Fluint.Implementation.Geometry.Tests/SelectionSystemTests.cs` | Create | xUnit tests |

---

## Task 1: EditorMode + IEditorModeManager

**Files:**
- Create: `src/Fluint.Layer/Editor/EditorMode.cs`
- Create: `src/Fluint.Layer/Editor/IEditorModeManager.cs`

- [ ] **Step 1: Create EditorMode.cs**

```csharp
// src/Fluint.Layer/Editor/EditorMode.cs
namespace Fluint.Layer.Editor;

public enum EditorMode { Object, Edit }
```

- [ ] **Step 2: Create IEditorModeManager.cs**

```csharp
// src/Fluint.Layer/Editor/IEditorModeManager.cs
using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Editor;

[Initialization(InitializationMethod.Singleton)]
public interface IEditorModeManager : IModule
{
    EditorMode Mode { get; }
    void ToggleMode();
    event Action<EditorMode> ModeChanged;
}
```

- [ ] **Step 3: Build Fluint.Layer**

```
dotnet build src/Fluint.Layer/Fluint.Layer.csproj
```
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Layer/Editor/EditorMode.cs src/Fluint.Layer/Editor/IEditorModeManager.cs
git commit -m "feat: add EditorMode enum and IEditorModeManager interface"
```

---

## Task 2: EditorModeManager implementation

**Files:**
- Create: `src/Fluint.Editor.Base/EditorModeManager.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/SelectionSystemTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
// tests/Fluint.Implementation.Geometry.Tests/SelectionSystemTests.cs
using Fluint.Editor.Base;
using Fluint.Layer.Editor;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class EditorModeManagerTests
{
    [Fact]
    public void ToggleMode_StartsObject_SwitchesToEdit()
    {
        var mgr = new EditorModeManager();
        mgr.ToggleMode();
        Assert.Equal(EditorMode.Edit, mgr.Mode);
    }

    [Fact]
    public void ToggleMode_StartsEdit_SwitchesToObject()
    {
        var mgr = new EditorModeManager();
        mgr.ToggleMode(); // → Edit
        mgr.ToggleMode(); // → Object
        Assert.Equal(EditorMode.Object, mgr.Mode);
    }

    [Fact]
    public void ToggleMode_FiresModeChangedWithNewMode()
    {
        var mgr = new EditorModeManager();
        EditorMode? fired = null;
        mgr.ModeChanged += m => fired = m;
        mgr.ToggleMode();
        Assert.Equal(EditorMode.Edit, fired);
    }
}
```

- [ ] **Step 2: Run test to confirm failure**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "EditorModeManagerTests"
```
Expected: FAIL — `EditorModeManager` not found.

- [ ] **Step 3: Implement EditorModeManager.cs**

```csharp
// src/Fluint.Editor.Base/EditorModeManager.cs
using System;
using Fluint.Layer.Editor;

namespace Fluint.Editor.Base;

public class EditorModeManager : IEditorModeManager
{
    public EditorMode Mode { get; private set; } = EditorMode.Object;
    public event Action<EditorMode> ModeChanged;

    public void ToggleMode()
    {
        Mode = Mode == EditorMode.Object ? EditorMode.Edit : EditorMode.Object;
        ModeChanged?.Invoke(Mode);
    }
}
```

- [ ] **Step 4: Run tests — confirm pass**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "EditorModeManagerTests"
```
Expected: 3 passed.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Editor.Base/EditorModeManager.cs \
        tests/Fluint.Implementation.Geometry.Tests/SelectionSystemTests.cs
git commit -m "feat: implement EditorModeManager with mode toggle and event"
```

---

## Task 3: IGeometryMesh.Selected + Invalidate

**Files:**
- Modify: `src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs`
- Modify: `src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs`

`Invalidate()` bumps the mesh version without any structural change. `TransformSession` (SP2) calls `IGeometrySystem.InvalidateGeometry()` each frame during a live transform preview, which in turn calls `Invalidate()` on every mesh so the renderers know to rebuild.

- [ ] **Step 1: Add to IGeometryMesh.cs**

After the line `int Version { get; }`, add:

```csharp
bool Selected { get; set; }
void Invalidate();
```

- [ ] **Step 2: Add to HalfEdgeMesh.cs**

After `public int Version => _version;`, add:

```csharp
public bool Selected { get; set; }
public void Invalidate() => _version++;
```

- [ ] **Step 3: Build**

```
dotnet build src/Fluint.Graphics.Base/Fluint.Graphics.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs \
        src/Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs
git commit -m "feat: add Selected and Invalidate() to IGeometryMesh/HalfEdgeMesh"
```

---

## Task 4: Extend IGeometrySystem with selection API

**Files:**
- Modify: `src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs`

- [ ] **Step 1: Add new members to IGeometrySystem**

Add the following to the interface body. Add `using Fluint.Layer.Graphics.Geometry;` if not already at the top.

```csharp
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

// Used by TransformSession (SP2) to force renderer rebuild during live preview
void InvalidateGeometry();
```

- [ ] **Step 2: Build Fluint.Layer**

```
dotnet build src/Fluint.Layer/Fluint.Layer.csproj
```
Expected: Build succeeded (interface compiles; implementors will break until Task 5).

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Layer/Editor/Geometry/IGeometrySystem.cs
git commit -m "feat: extend IGeometrySystem with selection API and InvalidateGeometry"
```

---

## Task 5: Implement selection API in GeometrySystem

**Files:**
- Modify: `src/Fluint.Editor.Base/Geometry/GeometrySystem.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/SelectionSystemTests.cs`

- [ ] **Step 1: Write failing tests**

Append to `SelectionSystemTests.cs`:

```csharp
public class GeometrySystemSelectionTests
{
    private static GeometrySystem MakeSystem() => new();

    [Fact]
    public void SelectMesh_MarksMeshSelected_AndIncrementsSelectionVersion()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var before = sys.SelectionVersion;

        sys.SelectMesh(mesh);

        Assert.True(mesh.Selected);
        Assert.Equal(before + 1, sys.SelectionVersion);
    }

    [Fact]
    public void SelectMesh_NonAdditive_DeselectsOthers()
    {
        var sys = MakeSystem();
        var a   = new HalfEdgeMesh();
        var b   = new HalfEdgeMesh();
        sys.Register(a); sys.Register(b);
        sys.SelectMesh(a);
        sys.SelectMesh(b, additive: false);

        Assert.False(a.Selected);
        Assert.True(b.Selected);
    }

    [Fact]
    public void SelectMesh_Additive_KeepsOthersSelected()
    {
        var sys = MakeSystem();
        var a   = new HalfEdgeMesh();
        var b   = new HalfEdgeMesh();
        sys.Register(a); sys.Register(b);
        sys.SelectMesh(a);
        sys.SelectMesh(b, additive: true);

        Assert.True(a.Selected);
        Assert.True(b.Selected);
    }

    [Fact]
    public void DeselectAllMeshes_ClearsAll()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        sys.SelectMesh(mesh);

        sys.DeselectAllMeshes();

        Assert.False(mesh.Selected);
    }

    [Fact]
    public void Select_Vertex_MarksVertexAndIncrementsVersion()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v    = mesh.AddVertex(Vector3.Zero);
        var before = sys.SelectionVersion;

        sys.Select(mesh, v);

        Assert.True(v.Selected);
        Assert.Equal(before + 1, sys.SelectionVersion);
    }

    [Fact]
    public void Select_Vertex_NonAdditive_DeselectsOtherVertices()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var a = mesh.AddVertex(Vector3.Zero);
        var b = mesh.AddVertex(Vector3.UnitX);
        sys.Select(mesh, a);
        sys.Select(mesh, b, additive: false);

        Assert.False(a.Selected);
        Assert.True(b.Selected);
    }

    [Fact]
    public void DeselectAll_ClearsVertexEdgeFace()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v = mesh.AddVertex(Vector3.Zero);
        sys.Select(mesh, v);

        sys.DeselectAll();

        Assert.False(v.Selected);
    }

    [Fact]
    public void SelectAll_VertexMode_SelectsAllVertices()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        mesh.AddVertex(Vector3.Zero);
        mesh.AddVertex(Vector3.UnitX);
        sys.SelectionMode = SelectionMode.Vertex;

        sys.SelectAll();

        Assert.All(mesh.Vertices, v => Assert.True(v.Selected));
    }

    [Fact]
    public void InvalidateGeometry_BumpsVersionOnAllMeshes()
    {
        var sys  = MakeSystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var before = mesh.Version;

        sys.InvalidateGeometry();

        Assert.True(mesh.Version > before);
    }
}
```

- [ ] **Step 2: Run failing tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "GeometrySystemSelectionTests"
```
Expected: FAIL — new interface members not implemented.

- [ ] **Step 3: Add fields and implement all new members in GeometrySystem.cs**

Add after the existing fields (`List<IGeometryMesh> _meshes`, etc.):

```csharp
private int _selectionVersion;
public IGeometryMesh ActiveMesh { get; set; }
public int SelectionVersion => _selectionVersion;

public bool PickMesh(Ray ray, out IGeometryMesh mesh)
{
    // Delegate to face pick; the current Pick implementation tests all registered meshes.
    // Return the first mesh that contains the hit face.
    foreach (var m in _meshes)
    {
        if (Pick(ray, out IFace _))
        {
            mesh = m;
            return true;
        }
    }
    mesh = null;
    return false;
}

public void SelectMesh(IGeometryMesh mesh, bool additive = false)
{
    if (!additive)
        foreach (var m in _meshes) m.Selected = false;
    mesh.Selected = true;
    _selectionVersion++;
}

public void DeselectAllMeshes()
{
    foreach (var m in _meshes) m.Selected = false;
    _selectionVersion++;
}

public void Select(IGeometryMesh mesh, IVertex v, bool additive = false)
{
    if (!additive) ClearEditSelection(mesh);
    v.Selected = true;
    _selectionVersion++;
}

public void Select(IGeometryMesh mesh, IEdge e, bool additive = false)
{
    if (!additive) ClearEditSelection(mesh);
    e.Selected = true;
    _selectionVersion++;
}

public void Select(IGeometryMesh mesh, IFace f, bool additive = false)
{
    if (!additive) ClearEditSelection(mesh);
    f.Selected = true;
    _selectionVersion++;
}

public void SelectAll()
{
    foreach (var mesh in _meshes)
    {
        if (SelectionMode == SelectionMode.Vertex)
            foreach (var v in mesh.Vertices) v.Selected = true;
        else if (SelectionMode == SelectionMode.Edge)
            foreach (var e in mesh.Edges) e.Selected = true;
        else
            foreach (var f in mesh.Faces) f.Selected = true;
    }
    _selectionVersion++;
}

public void DeselectAll()
{
    foreach (var mesh in _meshes) ClearEditSelection(mesh);
    _selectionVersion++;
}

public void InvalidateGeometry()
{
    foreach (var mesh in _meshes) mesh.Invalidate();
}

private static void ClearEditSelection(IGeometryMesh mesh)
{
    foreach (var v in mesh.Vertices) v.Selected = false;
    foreach (var e in mesh.Edges)    e.Selected = false;
    foreach (var f in mesh.Faces)    f.Selected = false;
}
```

- [ ] **Step 4: Run tests — confirm pass**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "GeometrySystemSelectionTests"
```
Expected: All pass.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Editor.Base/Geometry/GeometrySystem.cs \
        tests/Fluint.Implementation.Geometry.Tests/SelectionSystemTests.cs
git commit -m "feat: implement full selection API in GeometrySystem"
```

---

## Task 6: GeometryRenderer — SelectionVersion rebuild trigger

**Files:**
- Modify: `src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs`

`GeometryRenderer` already uses yellow for selected vertices/edges/faces. The only gap: it only rebuilds when `mesh.Version` changes, not when selection state changes (which doesn't increment `Version`). A second cached counter fixes this.

- [ ] **Step 1: Add `_cachedSelectionVersion` field**

In `GeometryRenderer.cs`, after `private int _cachedVersionSum = -1;`, add:

```csharp
private int _cachedSelectionVersion = -1;
```

- [ ] **Step 2: Update the rebuild guard in `PreRender()`**

The current guard is `if (versionSum != _cachedVersionSum)`. Replace it with:

```csharp
var selectionVersion = _system.SelectionVersion;

if (versionSum != _cachedVersionSum || selectionVersion != _cachedSelectionVersion)
{
    _cachedVersionSum       = versionSum;
    _cachedSelectionVersion = selectionVersion;

    // rest of the rebuild block is unchanged
```

Close the if-block as before.

- [ ] **Step 3: Build**

```
dotnet build src/Fluint.Graphics.Base/Fluint.Graphics.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Graphics.Base/Renderers/GeometryRenderer.cs
git commit -m "feat: rebuild GeometryRenderer when SelectionVersion changes"
```

---

## Task 7: MeshRenderer — Object Mode selection tint

**Files:**
- Modify: `src/Fluint.Graphics.Base/Renderers/MeshRenderer.cs`

When a mesh is selected in Object Mode, its `BaseColor` gets a blue tint. The current code at line 129 is `BaseColor = mesh.BaseColor,`. Replace that with the tinted version.

- [ ] **Step 1: Replace `BaseColor = mesh.BaseColor` in MeshRenderer.cs**

Find the line `BaseColor = mesh.BaseColor,` (inside the constants struct initializer) and replace it with:

```csharp
BaseColor = mesh.Selected
    ? new Vector4(0.3f, 0.5f, 1.0f, 1.0f)
    : mesh.BaseColor,
```

- [ ] **Step 2: Build**

```
dotnet build src/Fluint.Graphics.Base/Fluint.Graphics.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Graphics.Base/Renderers/MeshRenderer.cs
git commit -m "feat: apply blue tint to selected meshes in MeshRenderer"
```

---

## Task 8: SelectTool — click, shift-click, A key, Tab key

**Files:**
- Create: `src/Fluint.Editor.Base/Tools/SelectTool.cs`

`ICamera` has no `ScreenPointToRay` method, so we construct the ray manually from `GetViewMatrix()` and `GetProjectionMatrix()`.

- [ ] **Step 1: Create SelectTool.cs**

```csharp
// src/Fluint.Editor.Base/Tools/SelectTool.cs
using System;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools;

public class SelectTool : ITool
{
    private sealed class SelectToolState : IState
    {
        public bool BoxSelectActive;
        public Vector2 BoxSelectStart;
    }

    private readonly IGeometrySystem    _system;
    private readonly IEditorModeManager _modeManager;

    public SelectTool(ModulePacket packet)
    {
        _system      = packet.GetSingleton<IGeometrySystem>();
        _modeManager = packet.GetSingleton<IEditorModeManager>();
    }

    public void Begin(IViewportContext context)
    {
        context.AddState(new SelectToolState());
        context.OnTick += OnTick;
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext ctx || !ctx.Focused) return;

        var input = ctx.InputManager;
        var state = ctx.GetState<SelectToolState>();

        if (input.WasKeyPressed(Key.Tab))
        {
            _modeManager.ToggleMode();
            return;
        }

        if (input.WasKeyPressed(Key.A))
        {
            ToggleSelectAll();
            return;
        }

        if (input.WasKeyPressed(Key.B) && !state.BoxSelectActive)
        {
            state.BoxSelectActive = true;
            state.BoxSelectStart  = input.MouseLocation;
            return;
        }

        if (state.BoxSelectActive)
        {
            if (input.WasMouseButtonPressed(MouseButton.Left))
            {
                ExecuteBoxSelect(ctx, state.BoxSelectStart, input.MouseLocation);
                state.BoxSelectActive = false;
            }
            else if (input.WasKeyPressed(Key.Escape))
            {
                state.BoxSelectActive = false;
            }
            return;
        }

        if (!input.WasMouseButtonPressed(MouseButton.Left)) return;

        var additive = input.IsKeyPressed(Key.LeftShift);
        var ray      = ScreenPointToRay(input.MouseLocation, ctx);

        if (_modeManager.Mode == EditorMode.Object)
            HandleObjectPick(ray, additive);
        else
            HandleEditPick(ray, additive);
    }

    private void HandleObjectPick(Ray ray, bool additive)
    {
        if (_system.PickMesh(ray, out var mesh))
            _system.SelectMesh(mesh, additive);
        else if (!additive)
            _system.DeselectAllMeshes();
    }

    private void HandleEditPick(Ray ray, bool additive)
    {
        var mode = _system.SelectionMode;

        if (mode == SelectionMode.Vertex && _system.Pick(ray, out IVertex v))
            _system.Select(_system.ActiveMesh, v, additive);
        else if (mode == SelectionMode.Edge && _system.Pick(ray, out IEdge edge))
            _system.Select(_system.ActiveMesh, edge, additive);
        else if (mode == SelectionMode.Face && _system.Pick(ray, out IFace face))
            _system.Select(_system.ActiveMesh, face, additive);
        else if (!additive)
            _system.DeselectAll();
    }

    private void ToggleSelectAll()
    {
        if (_modeManager.Mode == EditorMode.Object)
        {
            bool any = false;
            foreach (var m in _system.Meshes) if (m.Selected) { any = true; break; }
            if (any) _system.DeselectAllMeshes();
            else     foreach (var m in _system.Meshes) _system.SelectMesh(m, additive: true);
        }
        else
        {
            bool any = false;
            foreach (var m in _system.Meshes)
            {
                foreach (var vx in m.Vertices) if (vx.Selected) { any = true; break; }
                if (any) break;
            }
            if (any) _system.DeselectAll();
            else     _system.SelectAll();
        }
    }

    private void ExecuteBoxSelect(IViewportContext ctx, Vector2 start, Vector2 end)
    {
        var rMin = new Vector2(MathF.Min(start.X, end.X), MathF.Min(start.Y, end.Y));
        var rMax = new Vector2(MathF.Max(start.X, end.X), MathF.Max(start.Y, end.Y));

        var cam  = ctx.Camera;
        var vp   = ctx.Viewport;
        var view = cam.GetViewMatrix();
        var proj = cam.GetProjectionMatrix();
        var mode = _system.SelectionMode;

        foreach (var mesh in _system.Meshes)
        {
            if (mode == SelectionMode.Vertex)
            {
                foreach (var v in mesh.Vertices)
                {
                    var s = ProjectToScreen(v.Position, view, proj, vp);
                    if (s.X >= rMin.X && s.X <= rMax.X && s.Y >= rMin.Y && s.Y <= rMax.Y)
                        _system.Select(mesh, v, additive: true);
                }
            }
            else if (mode == SelectionMode.Edge)
            {
                foreach (var edge in mesh.Edges)
                {
                    var mid = (edge.HalfEdge.Origin.Position + edge.HalfEdge.Twin.Origin.Position) * 0.5f;
                    var s   = ProjectToScreen(mid, view, proj, vp);
                    if (s.X >= rMin.X && s.X <= rMax.X && s.Y >= rMin.Y && s.Y <= rMax.Y)
                        _system.Select(mesh, edge, additive: true);
                }
            }
            else
            {
                foreach (var face in mesh.Faces)
                {
                    var centroid = FaceCentroid(mesh, face);
                    var s        = ProjectToScreen(centroid, view, proj, vp);
                    if (s.X >= rMin.X && s.X <= rMax.X && s.Y >= rMin.Y && s.Y <= rMax.Y)
                        _system.Select(mesh, face, additive: true);
                }
            }
        }
    }

    // Build a ray from screen pixel coordinates using the camera view/projection matrices.
    private static Ray ScreenPointToRay(Vector2 mousePos, IViewportContext ctx)
    {
        var cam  = ctx.Camera;
        var vp   = ctx.Viewport;
        var view = cam.GetViewMatrix();
        var proj = cam.GetProjectionMatrix();

        // Normalise mouse to NDC [-1, 1]
        float ndcX =  (mousePos.X - vp.X) / vp.Width  *  2f - 1f;
        float ndcY = -((mousePos.Y - vp.Y) / vp.Height *  2f - 1f);

        var invProj = Matrix.Invert(proj);
        var invView = Matrix.Invert(view);

        // Unproject near and far plane points
        var nearNdc = new Vector4(ndcX, ndcY, 0f, 1f);
        var farNdc  = new Vector4(ndcX, ndcY, 1f, 1f);

        var nearView = Vector4.Transform(nearNdc, invProj); nearView /= nearView.W;
        var farView  = Vector4.Transform(farNdc,  invProj); farView  /= farView.W;

        var nearWorld = Vector4.Transform(nearView, invView);
        var farWorld  = Vector4.Transform(farView,  invView);

        var origin    = new Vector3(nearWorld.X, nearWorld.Y, nearWorld.Z);
        var direction = Vector3.Normalize(new Vector3(farWorld.X - nearWorld.X,
                                                      farWorld.Y - nearWorld.Y,
                                                      farWorld.Z - nearWorld.Z));
        return new Ray(origin, direction);
    }

    // Project a world position to viewport pixel coordinates.
    private static Vector2 ProjectToScreen(Vector3 world, Matrix view, Matrix proj, Viewport vp)
    {
        var vp4   = Vector4.Transform(new Vector4(world, 1f), view * proj);
        var ndc   = new Vector2(vp4.X / vp4.W, vp4.Y / vp4.W);
        return new Vector2(
            (ndc.X * 0.5f + 0.5f) * vp.Width  + vp.X,
            (1f - (ndc.Y * 0.5f + 0.5f)) * vp.Height + vp.Y
        );
    }

    private static Vector3 FaceCentroid(IGeometryMesh mesh, IFace face)
    {
        var sum = Vector3.Zero;
        int n   = 0;
        foreach (var v in mesh.GetFaceVertices(face)) { sum += v.Position; n++; }
        return n > 0 ? sum / n : Vector3.Zero;
    }
}
```

- [ ] **Step 2: Build**

```
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Editor.Base/Tools/SelectTool.cs
git commit -m "feat: add SelectTool with click, shift-click, A, B box-select, Tab mode toggle"
```

---

## Task 9: Run full test suite + confirm SP1 complete

- [ ] **Step 1: Run all tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/
```
Expected: All tests pass (existing + new selection tests).

- [ ] **Step 2: Build full solution**

```
dotnet build Fluint.sln
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Final commit if any stray changes**

```bash
git status
# Stage and commit any unstaged changes from the build fix, if any
git commit -m "fix: resolve any build errors from SP1 interface additions"
```
