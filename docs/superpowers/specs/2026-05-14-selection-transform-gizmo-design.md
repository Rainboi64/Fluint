# Selection, Modal Transform & Gizmo Design

**Goal:** Blender-style selection and modal transforms (G/S/R + axis constraints + numeric input) with a ported ImGuizmo C# gizmo, across both Object Mode and Edit Mode.

**Architecture:** Three sequential sub-projects — Editor Mode + Selection, Modal Transform Engine, ImGuizmo C# Port. Each produces working, testable software. A `TransformSession` state machine is the core shared abstraction: created by keyboard shortcut or gizmo click, mutates vertex positions as live preview each frame, confirms via an `ICommand` pushed to an undo stack.

**Tech Stack:** C#, ImGui.NET (ImDrawListPtr for gizmo rendering), existing half-edge mesh (`HalfEdgeMesh`), existing `IGeometrySystem`, existing `ITool` / `IBindingsManager` / `IInputManager` infrastructure.

---

## Sub-project 1: Editor Mode + Selection

### Editor Mode

Two modes: **Object Mode** (select/transform whole meshes) and **Edit Mode** (select/transform vertices/edges/faces within a mesh). `Tab` toggles between them.

`IEditorModeManager` is a singleton that owns the current `EditorMode` and fires a `ModeChanged` event on switch. Entering Edit Mode sets `IGeometrySystem.ActiveMesh` to the currently selected mesh. Exiting returns to Object Mode with that mesh still selected.

```csharp
public enum EditorMode { Object, Edit }

[Initialization(InitializationMethod.Singleton)]
public interface IEditorModeManager : IModule
{
    EditorMode Mode { get; }
    void ToggleMode();
    event Action<EditorMode> ModeChanged;
}
```

`IGeometryMesh` gains `bool Selected` for Object Mode mesh-level selection. `IGeometrySystem` gains `IGeometryMesh ActiveMesh` for the mesh being edited in Edit Mode.

**New files:**
- `Fluint.Layer/Editor/EditorMode.cs`
- `Fluint.Layer/Editor/IEditorModeManager.cs`
- `Fluint.Editor.Base/EditorModeManager.cs`

**Modified:**
- `Fluint.Layer/Graphics/Geometry/IGeometryMesh.cs` — add `bool Selected`
- `Fluint.Graphics.Base/Geometry/HalfEdgeMesh.cs` — implement `Selected`
- `Fluint.Layer/Editor/Geometry/IGeometrySystem.cs` — add `ActiveMesh`
- `Fluint.Editor.Base/Geometry/GeometrySystem.cs` — implement `ActiveMesh`

---

### Selection System

All selection mutations go through `IGeometrySystem` methods so it can increment `SelectionVersion`. Renderers watch this counter to know when to rebuild.

```csharp
// Added to IGeometrySystem
int SelectionVersion { get; }

// Object mode
void SelectMesh(IGeometryMesh mesh, bool additive = false);
void DeselectAllMeshes();

// Edit mode
void Select(IGeometryMesh mesh, IVertex v,  bool additive = false);
void Select(IGeometryMesh mesh, IEdge e,    bool additive = false);
void Select(IGeometryMesh mesh, IFace f,    bool additive = false);
void SelectAll();
void DeselectAll();
```

Each method increments `SelectionVersion`. The existing `Pick(ray, out IVertex/IEdge/IFace)` methods stay as the hit-testing layer — `SelectTool` calls `Pick` then `Select`.

**`SelectTool`** (`ITool` implementation):
- Left-click → `Pick` → `Select(additive: false)`
- Shift+click → `Pick` → `Select(additive: true)`
- `A` → `SelectAll()` / `DeselectAll()` toggle
- `B` → box-select: capture drag rectangle, project all elements to NDC via camera view-projection, select those inside
- `Tab` → `IEditorModeManager.ToggleMode()`

`GeometryRenderer.PreRender()` gains a second cached value `_cachedSelectionVersion`. If either `versionSum` or `selectionVersion` changes, the edge vertex list rebuilds and selected elements get the yellow highlight color.

`MeshRenderer.PreRender()` checks `mesh.Selected` in Object Mode and applies a blue tint to `BaseColor` when true.

**New files:**
- `Fluint.Editor.Base/Tools/SelectTool.cs`

**Modified:**
- `Fluint.Layer/Editor/Geometry/IGeometrySystem.cs` — `SelectionVersion` + select methods
- `Fluint.Editor.Base/Geometry/GeometrySystem.cs` — implement new methods
- `Fluint.Graphics.Base/Renderers/GeometryRenderer.cs` — `_cachedSelectionVersion`
- `Fluint.Graphics.Base/Renderers/MeshRenderer.cs` — Object Mode selection tint

---

## Sub-project 2: Modal Transform Engine

### Command Pattern & Undo Stack

Every confirmed transform is an `ICommand` pushed onto a global undo stack.

```csharp
public interface ICommand
{
    void Execute();
    void Undo();
}

[Initialization(InitializationMethod.Singleton)]
public interface IUndoStack : IModule
{
    void Push(ICommand command);  // executes and records
    void Undo();
    void Redo();
    void Clear();
}
```

`TransformCommand` stores a snapshot of affected vertex positions before and after. On `Undo` it restores the before-snapshot; `Execute` restores the after-snapshot (used for redo). Object Mode transforms store the mesh transform matrix before/after.

`Ctrl+Z` → `Undo()`, `Ctrl+Shift+Z` → `Redo()`, wired in `TransformTool`.

**New files:**
- `Fluint.Layer/Editor/ICommand.cs`
- `Fluint.Layer/Editor/IUndoStack.cs`
- `Fluint.Editor.Base/UndoStack.cs`
- `Fluint.Editor.Base/Commands/TransformCommand.cs`

---

### TransformSession (Modal State Machine)

`TransformSession` is created on G/S/R keypress or gizmo handle click. It lives for one operation, mutates vertex positions as a live preview each frame, and dies on confirm or cancel.

```csharp
public enum TransformType  { Translate, Scale, Rotate }
public enum AxisConstraint { Free, X, Y, Z, LocalX, LocalY, LocalZ }

public class TransformSession
{
    public TransformType   Type       { get; }
    public AxisConstraint  Constraint { get; private set; }
    public string          NumericInput { get; private set; }

    // Created with a snapshot of selected vertex positions
    public TransformSession(TransformType type, AxisConstraint constraint,
                            IGeometrySystem system, IUndoStack undoStack);

    public void Update(Vector2 mouseDelta, Matrix viewProj);
    public void SetConstraint(AxisConstraint axis);  // X/Y/Z key — call twice for local
    public void AppendNumericInput(char c);           // digit / '-' / '.' / Backspace
    public bool Confirm();   // Enter or LMB — pushes TransformCommand, returns true
    public void Cancel();    // Escape or RMB — restores snapshot
}
```

**Each frame**, `Update` computes a world-space delta from mouse movement, masks by axis constraint, and directly writes to `IVertex.Position`. On `Cancel`, original positions are restored from the snapshot. On `Confirm`, `undoStack.Push(new TransformCommand(before, after))` is called — vertices are already in final position so `Execute` is a no-op and `Undo` restores the before-snapshot.

**Axis constraint math:**
- `Free` translate: map mouse XY to the world plane at selection centroid depth
- `X/Y/Z`: project mouse movement onto the world axis in screen space, scale by depth
- `LocalX/Y/Z`: same but use `ActiveMesh`'s local axis vectors
- `Scale`: mouse distance from session-start centroid → scale factor, constrained to axis if locked
- `Rotate`: mouse angle around screen-space centroid → rotation, around world/local axis if locked

**Numeric input:** while a number is being typed, `Update` ignores mouse movement and uses the typed value as the exact delta magnitude instead.

**Pivot point:** centroid computed once at session start. Edit Mode: mean of selected vertex positions. Object Mode: bounding box center of selected meshes.

After each `Update`, `IGeometrySystem.InvalidateGeometry()` is called to bump all active mesh versions, forcing `MeshRenderer` and `GeometryRenderer` to rebuild.

**New files:**
- `Fluint.Layer/Editor/Transform/TransformType.cs`
- `Fluint.Layer/Editor/Transform/AxisConstraint.cs`
- `Fluint.Editor.Base/Transform/TransformSession.cs`

---

### TransformTool & HUD

**`TransformTool`** (`ITool`) holds a `TransformSession?` (null when idle):

| Input | Action |
|---|---|
| `G` or `T` | New Translate session |
| `S` | New Scale session |
| `R` | New Rotate session |
| `X` / `Y` / `Z` | `SetConstraint` (second press of same key → local) |
| Digit / `-` / `.` | `AppendNumericInput` |
| `Backspace` | `AppendNumericInput('\b')` |
| `Enter` / LMB | `Confirm()` |
| `Escape` / RMB | `Cancel()` |
| `Ctrl+Z` | `_undoStack.Undo()` |
| `Ctrl+Shift+Z` | `_undoStack.Redo()` |

**`TransformHUD`** draws a small ImGui overlay anchored to the bottom-left of the viewport, visible only when a session is active:

```
[TRANSLATE]  X  |  1.500
```

Shows transform type, active axis constraint (highlighted), and numeric input or live delta.

**Modified:**
- `Fluint.Layer/Editor/Geometry/IGeometrySystem.cs` — add `InvalidateGeometry()`
- `Fluint.Editor.Base/Geometry/GeometrySystem.cs` — implement `InvalidateGeometry()`
- `Fluint.Editor.Base/ViewportRenderer.cs` — wire `TransformTool` tick + `TransformHUD`

**New files:**
- `Fluint.Editor.Base/Tools/TransformTool.cs`
- `Fluint.Editor.Base/UI/TransformHUD.cs`

---

## Sub-project 3: ImGuizmo C# Port

### Port Scope & Structure

ImGuizmo (~2,000 lines C++) is ported in two layers: pure math and ImGui draw calls. Only translate, rotate, scale, and view cube are ported. All GLM vector/matrix types map to existing `Fluint.Layer.Mathematics` types. All `ImDrawList` calls map to `ImGui.NET`'s `ImDrawListPtr`.

**`ImGuizmoMath.cs`** — pure static math, no ImGui, no engine dependencies. Easily unit-tested.
- World-to-screen projection
- Ray-plane and ray-cylinder intersection
- Axis-to-screen-space vector mapping
- Screen-space angle computation (for rotate)

**`ImGuizmoRenderer.cs`** — draws handles to `ImGui.GetWindowDrawList()`.
```csharp
public static void DrawTranslate(ImDrawListPtr dl, Matrix view, Matrix proj,
                                  Vector3 position, GizmoHandle hovered);
public static void DrawRotate   (ImDrawListPtr dl, Matrix view, Matrix proj,
                                  Vector3 position, GizmoHandle hovered);
public static void DrawScale    (ImDrawListPtr dl, Matrix view, Matrix proj,
                                  Vector3 position, GizmoHandle hovered);
```

**`ImGuizmoHitTest.cs`** — returns which handle (if any) is under the cursor. Runs every frame (cheap ray-distance tests).
```csharp
public static GizmoHandle Test(Vector2 mousePos, Matrix view, Matrix proj, Vector3 position);
```

**`GizmoHandle.cs`** enum:
```csharp
public enum GizmoHandle
{
    None,
    TranslateX, TranslateY, TranslateZ,
    TranslateXY, TranslateYZ, TranslateXZ,
    RotateX, RotateY, RotateZ, RotateScreen,
    ScaleX, ScaleY, ScaleZ, ScaleXYZ
}
```

---

### Handle Interaction & TransformSession Integration

`TransformGizmo` orchestrates hit-testing, rendering, and session creation:

```csharp
public class TransformGizmo
{
    public void Tick(Vector2 mousePos, bool mouseDown, bool mouseReleased,
                     Vector2 mouseDelta, Matrix view, Matrix proj)
    {
        var centroid = ComputeSelectionCentroid();
        var hovered  = ImGuizmoHitTest.Test(mousePos, view, proj, centroid);

        if (hovered != GizmoHandle.None && mouseDown && _session == null)
            _session = new TransformSession(
                HandleToTransformType(hovered),
                HandleToAxisConstraint(hovered),
                _geometrySystem, _undoStack);

        if (_session != null)
        {
            _session.Update(mouseDelta, view * proj);
            if (mouseReleased) _session.Confirm();
        }

        DrawActiveMode(view, proj, centroid, hovered);
    }
}
```

The centroid is recomputed each frame from `IGeometrySystem` selection state. The `ref Matrix transform` ImGuizmo expects is built from the centroid for display only — nothing is stored.

---

### Visual Design & Wiring

**Handle colors:**
- X axis → red `(1.0, 0.2, 0.2)`
- Y axis → green `(0.2, 1.0, 0.2)`
- Z axis → blue `(0.2, 0.2, 1.0)`
- Plane handles → same color as missing axis, 30% opacity fill
- Hovered → white tint overlay
- Active (being dragged) → yellow `(1.0, 0.85, 0.0)`

**Translate:** three arrows (line + cone tip) + three inset square plane handles. **Rotate:** three circles (one per axis) + outer screen-space ring. **Scale:** three lines with cube tips + center cube for uniform scale. All handles are constant screen-space size (scale by distance from camera).

**`ViewCubeRenderer`** — small orientation cube in the viewport corner drawn via ImGuizmo's view cube sub-component. Clicking a face snaps the camera to that orthographic view axis. Independent of transforms.

**Wiring:** `TransformGizmo` and `ViewCubeRenderer` run in the ImGui render pass inside `ViewportRenderer.Render()`, after the 3D scene submission, inside the viewport's `ImGui.Begin`/`ImGui.End` block.

**New files:**
- `Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoMath.cs`
- `Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoRenderer.cs`
- `Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoHitTest.cs`
- `Fluint.Editor.Base/Gizmos/ImGuizmo/GizmoHandle.cs`
- `Fluint.Editor.Base/Gizmos/TransformGizmo.cs`
- `Fluint.Editor.Base/Gizmos/ViewCubeRenderer.cs`

**Modified:**
- `Fluint.Editor.Base/ViewportRenderer.cs` — wire `TransformGizmo` and `ViewCubeRenderer` into ImGui pass
