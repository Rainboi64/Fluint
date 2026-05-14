# Selection, Transform & Gizmo — Sub-Project 2: Modal Transform Engine

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Blender-style G/S/R modal transforms with axis constraints, numeric input, and a push-onto-undo-stack confirm model.

**Architecture:** `TransformSession` is a short-lived state machine created on G/S/R keypress. Each `Update()` call computes the total displacement from drag-start (not per-frame delta) and writes it directly to selected vertex positions via snapshots, then calls `InvalidateGeometry()`. On `Confirm()`, a `TransformCommand` capturing the before/after snapshots is pushed onto `IUndoStack`. `TransformTool` owns the current session and routes all keyboard/mouse input. `TransformHUD` is an ImGui overlay visible only when a session is active.

**Tech Stack:** C#, Fluint.Layer.Mathematics (Vector2/3/4, Matrix, Ray), `ImGui.NET`, xUnit.

**Prerequisite:** SP1 complete (IGeometrySystem.InvalidateGeometry, ActiveMesh, SelectionVersion).

---

## File Map

| Path | Action | Responsibility |
|---|---|---|
| `src/Fluint.Layer/Editor/ICommand.cs` | Create | Command pattern interface |
| `src/Fluint.Layer/Editor/IUndoStack.cs` | Create | Undo/redo stack interface |
| `src/Fluint.Editor.Base/UndoStack.cs` | Create | Concrete stack implementation |
| `src/Fluint.Layer/Editor/Transform/TransformType.cs` | Create | Translate / Scale / Rotate enum |
| `src/Fluint.Layer/Editor/Transform/AxisConstraint.cs` | Create | Free / X / Y / Z / LocalX / LocalY / LocalZ |
| `src/Fluint.Editor.Base/Commands/TransformCommand.cs` | Create | Undo/redo a vertex position change |
| `src/Fluint.Editor.Base/Transform/TransformSession.cs` | Create | Per-operation state machine |
| `src/Fluint.Editor.Base/Tools/TransformTool.cs` | Create | Routes G/S/R keys to sessions |
| `src/Fluint.Editor.Base/UI/TransformHUD.cs` | Create | ImGui overlay during active session |
| `src/Fluint.Editor.Base/ViewportRenderer.cs` | Modify | Wire TransformTool + TransformHUD |
| `tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs` | Create | xUnit tests |

---

## Task 1: ICommand + IUndoStack interfaces

**Files:**
- Create: `src/Fluint.Layer/Editor/ICommand.cs`
- Create: `src/Fluint.Layer/Editor/IUndoStack.cs`

- [ ] **Step 1: Create ICommand.cs**

```csharp
// src/Fluint.Layer/Editor/ICommand.cs
namespace Fluint.Layer.Editor;

public interface ICommand
{
    void Execute();
    void Undo();
}
```

- [ ] **Step 2: Create IUndoStack.cs**

```csharp
// src/Fluint.Layer/Editor/IUndoStack.cs
using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Editor;

[Initialization(InitializationMethod.Singleton)]
public interface IUndoStack : IModule
{
    void Push(ICommand command);   // executes and records
    void Undo();
    void Redo();
    void Clear();
}
```

- [ ] **Step 3: Build Fluint.Layer**

```
dotnet build src/Fluint.Layer/Fluint.Layer.csproj
```
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Layer/Editor/ICommand.cs src/Fluint.Layer/Editor/IUndoStack.cs
git commit -m "feat: add ICommand and IUndoStack interfaces"
```

---

## Task 2: UndoStack implementation

**Files:**
- Create: `src/Fluint.Editor.Base/UndoStack.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs`

- [ ] **Step 1: Write failing tests**

```csharp
// tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs
using System.Collections.Generic;
using Fluint.Editor.Base;
using Fluint.Layer.Editor;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class UndoStackTests
{
    private sealed class TrackingCommand : ICommand
    {
        public readonly List<string> Log = new();
        public void Execute() => Log.Add("execute");
        public void Undo()    => Log.Add("undo");
    }

    [Fact]
    public void Push_ExecutesCommand()
    {
        var stack = new UndoStack();
        var cmd   = new TrackingCommand();
        stack.Push(cmd);
        Assert.Contains("execute", cmd.Log);
    }

    [Fact]
    public void Undo_CallsCommandUndo()
    {
        var stack = new UndoStack();
        var cmd   = new TrackingCommand();
        stack.Push(cmd);
        stack.Undo();
        Assert.Contains("undo", cmd.Log);
    }

    [Fact]
    public void Redo_AfterUndo_ExecutesAgain()
    {
        var stack = new UndoStack();
        var cmd   = new TrackingCommand();
        stack.Push(cmd);
        stack.Undo();
        stack.Redo();
        Assert.Equal(2, cmd.Log.FindAll(s => s == "execute").Count);
    }

    [Fact]
    public void Undo_EmptyStack_DoesNotThrow()
    {
        var stack = new UndoStack();
        var ex    = Record.Exception(() => stack.Undo());
        Assert.Null(ex);
    }

    [Fact]
    public void Push_AfterUndo_ClearsRedoStack()
    {
        var stack = new UndoStack();
        var a     = new TrackingCommand();
        var b     = new TrackingCommand();
        stack.Push(a);
        stack.Undo();
        stack.Push(b);
        stack.Redo(); // nothing to redo; b is now the head
        Assert.Equal(1, b.Log.FindAll(s => s == "execute").Count);
    }
}
```

- [ ] **Step 2: Run failing tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "UndoStackTests"
```
Expected: FAIL — `UndoStack` not found.

- [ ] **Step 3: Implement UndoStack.cs**

```csharp
// src/Fluint.Editor.Base/UndoStack.cs
using System.Collections.Generic;
using Fluint.Layer.Editor;

namespace Fluint.Editor.Base;

public class UndoStack : IUndoStack
{
    private readonly Stack<ICommand> _undo = new();
    private readonly Stack<ICommand> _redo = new();

    public void Push(ICommand command)
    {
        command.Execute();
        _undo.Push(command);
        _redo.Clear();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var cmd = _undo.Pop();
        cmd.Undo();
        _redo.Push(cmd);
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var cmd = _redo.Pop();
        cmd.Execute();
        _undo.Push(cmd);
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
```

- [ ] **Step 4: Run tests — confirm pass**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "UndoStackTests"
```
Expected: All 5 pass.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Editor.Base/UndoStack.cs \
        tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs
git commit -m "feat: implement UndoStack with push/undo/redo"
```

---

## Task 3: TransformType + AxisConstraint enums

**Files:**
- Create: `src/Fluint.Layer/Editor/Transform/TransformType.cs`
- Create: `src/Fluint.Layer/Editor/Transform/AxisConstraint.cs`

- [ ] **Step 1: Create TransformType.cs**

```csharp
// src/Fluint.Layer/Editor/Transform/TransformType.cs
namespace Fluint.Layer.Editor.Transform;

public enum TransformType { Translate, Scale, Rotate }
```

- [ ] **Step 2: Create AxisConstraint.cs**

```csharp
// src/Fluint.Layer/Editor/Transform/AxisConstraint.cs
namespace Fluint.Layer.Editor.Transform;

public enum AxisConstraint
{
    Free,
    X, Y, Z,
    LocalX, LocalY, LocalZ
}
```

- [ ] **Step 3: Build**

```
dotnet build src/Fluint.Layer/Fluint.Layer.csproj
```
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Layer/Editor/Transform/TransformType.cs \
        src/Fluint.Layer/Editor/Transform/AxisConstraint.cs
git commit -m "feat: add TransformType and AxisConstraint enums"
```

---

## Task 4: TransformCommand

**Files:**
- Create: `src/Fluint.Editor.Base/Commands/TransformCommand.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs`

- [ ] **Step 1: Write failing tests**

Append to `TransformTests.cs`:

```csharp
public class TransformCommandTests
{
    [Fact]
    public void Execute_RestoresAfterPositions()
    {
        var sys  = new GeometrySystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v    = mesh.AddVertex(Vector3.Zero);

        var before = new Dictionary<IVertex, Vector3> { [v] = Vector3.Zero };
        var after  = new Dictionary<IVertex, Vector3> { [v] = Vector3.UnitX };
        var cmd    = new TransformCommand(before, after, sys);

        cmd.Execute();

        Assert.Equal(Vector3.UnitX, v.Position);
    }

    [Fact]
    public void Undo_RestoresBeforePositions()
    {
        var sys  = new GeometrySystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v    = mesh.AddVertex(Vector3.UnitX);

        var before = new Dictionary<IVertex, Vector3> { [v] = Vector3.Zero };
        var after  = new Dictionary<IVertex, Vector3> { [v] = Vector3.UnitX };
        var cmd    = new TransformCommand(before, after, sys);

        cmd.Undo();

        Assert.Equal(Vector3.Zero, v.Position);
    }
}
```

- [ ] **Step 2: Run failing tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "TransformCommandTests"
```
Expected: FAIL — `TransformCommand` not found.

- [ ] **Step 3: Implement TransformCommand.cs**

```csharp
// src/Fluint.Editor.Base/Commands/TransformCommand.cs
using System.Collections.Generic;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Commands;

public sealed class TransformCommand : ICommand
{
    private readonly Dictionary<IVertex, Vector3> _before;
    private readonly Dictionary<IVertex, Vector3> _after;
    private readonly IGeometrySystem               _system;

    public TransformCommand(
        Dictionary<IVertex, Vector3> before,
        Dictionary<IVertex, Vector3> after,
        IGeometrySystem system)
    {
        _before = before;
        _after  = after;
        _system = system;
    }

    public void Execute()
    {
        foreach (var (v, pos) in _after) v.Position = pos;
        _system.InvalidateGeometry();
    }

    public void Undo()
    {
        foreach (var (v, pos) in _before) v.Position = pos;
        _system.InvalidateGeometry();
    }
}
```

- [ ] **Step 4: Run tests — confirm pass**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "TransformCommandTests"
```
Expected: 2 passed.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Editor.Base/Commands/TransformCommand.cs \
        tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs
git commit -m "feat: implement TransformCommand with before/after vertex snapshots"
```

---

## Task 5: TransformSession — foundation, translate, constraints

**Files:**
- Create: `src/Fluint.Editor.Base/Transform/TransformSession.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs`

The session captures a snapshot of all selected vertex positions at construction. `Update()` applies the total displacement since drag-start (not the per-frame delta) by accumulating the NDC offset from the centroid — so errors don't accumulate. For axis constraints, the world delta is projected onto the constraint vector.

- [ ] **Step 1: Write failing tests**

Append to `TransformTests.cs`:

```csharp
public class TransformSessionTests
{
    private static (GeometrySystem sys, HalfEdgeMesh mesh, IVertex v) MakeScene()
    {
        var sys  = new GeometrySystem();
        var mesh = new HalfEdgeMesh();
        sys.Register(mesh);
        var v = mesh.AddVertex(Vector3.Zero);
        v.Selected = true;
        sys.ActiveMesh = mesh;
        return (sys, mesh, v);
    }

    private static Matrix MakeViewProj()
    {
        // Simple orthographic from slightly above
        var view = Matrix.LookAtRH(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY);
        var proj = Matrix.PerspectiveFovRH(MathF.PI / 3f, 1f, 0.1f, 100f);
        return view * proj;
    }

    [Fact]
    public void Cancel_RestoresOriginalPositions()
    {
        var (sys, _, v) = MakeScene();
        var session = new TransformSession(TransformType.Translate, AxisConstraint.Free, sys, new UndoStack());
        session.Update(new Vector2(100, 0), MakeViewProj(), new Vector2(800, 600), Vector2.Zero);
        session.Cancel();
        Assert.Equal(Vector3.Zero, v.Position);
    }

    [Fact]
    public void Confirm_PushesCommandToUndoStack_AndCanBeUndone()
    {
        var (sys, _, v) = MakeScene();
        var undoStack = new UndoStack();
        var session   = new TransformSession(TransformType.Translate, AxisConstraint.Free, sys, undoStack);
        session.Update(new Vector2(100, 0), MakeViewProj(), new Vector2(800, 600), Vector2.Zero);
        var posAfter = v.Position;
        session.Confirm();

        undoStack.Undo();

        Assert.Equal(Vector3.Zero, v.Position);
    }

    [Fact]
    public void NumericInput_OverridesMouseDelta_ForTranslate_X()
    {
        var (sys, _, v) = MakeScene();
        var session = new TransformSession(TransformType.Translate, AxisConstraint.X, sys, new UndoStack());
        session.AppendNumericInput('2');
        // Pass zero mouse delta — numeric value should drive it
        session.Update(Vector2.Zero, MakeViewProj(), new Vector2(800, 600), Vector2.Zero);
        // X position should be exactly 2
        Assert.Equal(2f, v.Position.X, precision: 3);
        Assert.Equal(0f, v.Position.Y, precision: 3);
    }
}
```

- [ ] **Step 2: Run failing tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "TransformSessionTests"
```
Expected: FAIL — `TransformSession` not found.

- [ ] **Step 3: Create TransformSession.cs**

```csharp
// src/Fluint.Editor.Base/Transform/TransformSession.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Base.Commands;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Transform;

public sealed class TransformSession
{
    public TransformType   Type        { get; }
    public AxisConstraint  Constraint  { get; private set; }
    public string          NumericInput => _numericInput;

    private readonly IGeometrySystem               _system;
    private readonly IUndoStack                    _undoStack;
    private readonly Dictionary<IVertex, Vector3>  _beforeSnapshot;
    private readonly Vector3                       _centroid;
    private readonly List<IVertex>                 _targets;

    // Tracks accumulated NDC offset from drag start
    private Vector2 _ndcAccumulated;
    // Tracks accumulated screen-space angle delta (for rotate)
    private float   _angleAccumulated;
    // Tracks accumulated scale ratio (for scale)
    private float   _scaleAccumulated = 1f;
    private Vector2 _prevMousePos;
    private bool    _firstUpdate = true;

    private string  _numericInput = string.Empty;
    private int     _constraintPressCount;
    private AxisConstraint _lastConstraintKey;

    public TransformSession(TransformType type, AxisConstraint constraint,
                            IGeometrySystem system, IUndoStack undoStack)
    {
        Type       = type;
        Constraint = constraint;
        _system    = system;
        _undoStack = undoStack;

        // Collect selected vertices from active mesh (edit mode) or all selected meshes (object mode)
        _targets = new List<IVertex>();
        foreach (var mesh in system.Meshes)
        {
            if (system.ActiveMesh != null && mesh == system.ActiveMesh)
                _targets.AddRange(mesh.Vertices.Where(v => v.Selected));
            else if (mesh.Selected)
                _targets.AddRange(mesh.Vertices);
        }

        // Take before-snapshot and compute centroid
        _beforeSnapshot = new Dictionary<IVertex, Vector3>(_targets.Count);
        var sum = Vector3.Zero;
        foreach (var v in _targets)
        {
            _beforeSnapshot[v] = v.Position;
            sum += v.Position;
        }
        _centroid = _targets.Count > 0 ? sum / _targets.Count : Vector3.Zero;
    }

    // mouseDelta: screen-pixel delta this frame.
    // viewProj:   current view * projection matrix.
    // viewportSize: viewport width/height in pixels.
    // mousePos:   absolute mouse position (used by scale/rotate).
    public void Update(Vector2 mouseDelta, Matrix viewProj, Vector2 viewportSize, Vector2 mousePos)
    {
        if (_firstUpdate)
        {
            _prevMousePos = mousePos;
            _firstUpdate  = false;
        }

        if (!string.IsNullOrEmpty(_numericInput))
        {
            ApplyNumericValue(viewProj);
            return;
        }

        switch (Type)
        {
            case TransformType.Translate: ApplyTranslate(mouseDelta, viewProj, viewportSize); break;
            case TransformType.Scale:     ApplyScale(mousePos);                               break;
            case TransformType.Rotate:    ApplyRotate(mousePos, viewProj, viewportSize);      break;
        }

        _prevMousePos = mousePos;
        _system.InvalidateGeometry();
    }

    public void SetConstraint(AxisConstraint axis)
    {
        // Press the same key twice → switch to Local variant
        if (axis == _lastConstraintKey && _constraintPressCount == 1)
        {
            Constraint = axis switch
            {
                AxisConstraint.X => AxisConstraint.LocalX,
                AxisConstraint.Y => AxisConstraint.LocalY,
                AxisConstraint.Z => AxisConstraint.LocalZ,
                _                => axis
            };
            _constraintPressCount = 0;
        }
        else
        {
            Constraint           = axis;
            _lastConstraintKey   = axis;
            _constraintPressCount = 1;
        }
        // Reset accumulated delta so constraint change takes effect from current position
        _ndcAccumulated   = Vector2.Zero;
        _scaleAccumulated = 1f;
        _angleAccumulated = 0f;
        _firstUpdate      = true;
    }

    public void AppendNumericInput(char c)
    {
        if (c == '\b')
        {
            if (_numericInput.Length > 0)
                _numericInput = _numericInput[..^1];
        }
        else if (char.IsDigit(c) || c == '-' || c == '.')
        {
            _numericInput += c;
        }
    }

    public bool Confirm()
    {
        var after = new Dictionary<IVertex, Vector3>(_targets.Count);
        foreach (var v in _targets) after[v] = v.Position;
        _undoStack.Push(new TransformCommand(_beforeSnapshot, after, _system));
        return true;
    }

    public void Cancel()
    {
        foreach (var (v, pos) in _beforeSnapshot) v.Position = pos;
        _system.InvalidateGeometry();
    }

    // ── Translate ──────────────────────────────────────────────────────────

    private void ApplyTranslate(Vector2 mouseDelta, Matrix viewProj, Vector2 viewportSize)
    {
        // Accumulate mouse delta in NDC space
        _ndcAccumulated += new Vector2(
             mouseDelta.X / viewportSize.X * 2f,
            -mouseDelta.Y / viewportSize.Y * 2f  // screen Y is inverted
        );

        // Unproject: centroid NDC + accumulated offset → world position
        var invVP         = Matrix.Invert(viewProj);
        var centroidClip  = Vector4.Transform(new Vector4(_centroid, 1f), viewProj);
        var centroidNdc   = centroidClip / centroidClip.W;

        var targetNdc     = new Vector4(centroidNdc.X + _ndcAccumulated.X,
                                        centroidNdc.Y + _ndcAccumulated.Y,
                                        centroidNdc.Z, 1f);
        var targetWorld   = Vector4.Transform(targetNdc, invVP);
        targetWorld      /= targetWorld.W;

        var totalDelta = new Vector3(targetWorld.X, targetWorld.Y, targetWorld.Z) - _centroid;
        totalDelta     = ConstrainTranslate(totalDelta, viewProj);

        foreach (var v in _targets)
            v.Position = _beforeSnapshot[v] + totalDelta;
    }

    private Vector3 ConstrainTranslate(Vector3 delta, Matrix viewProj)
    {
        return Constraint switch
        {
            AxisConstraint.X      => new Vector3(delta.X, 0, 0),
            AxisConstraint.Y      => new Vector3(0, delta.Y, 0),
            AxisConstraint.Z      => new Vector3(0, 0, delta.Z),
            AxisConstraint.LocalX => ProjectOntoAxis(delta, GetLocalAxis(0)),
            AxisConstraint.LocalY => ProjectOntoAxis(delta, GetLocalAxis(1)),
            AxisConstraint.LocalZ => ProjectOntoAxis(delta, GetLocalAxis(2)),
            _                     => delta
        };
    }

    // ── Scale ──────────────────────────────────────────────────────────────

    private void ApplyScale(Vector2 mousePos)
    {
        var mouseDelta    = mousePos - _prevMousePos;
        // Use horizontal mouse movement as scale driver; right = grow, left = shrink
        var scaleDelta    = 1f + mouseDelta.X * 0.005f;
        _scaleAccumulated *= scaleDelta;
        var scale         = MathF.Max(_scaleAccumulated, 0.001f);

        foreach (var v in _targets)
        {
            var offset = _beforeSnapshot[v] - _centroid;
            offset     = ConstrainScale(offset, scale);
            v.Position = _centroid + offset;
        }
    }

    private Vector3 ConstrainScale(Vector3 offset, float scale)
    {
        return Constraint switch
        {
            AxisConstraint.X      => new Vector3(offset.X * scale, offset.Y, offset.Z),
            AxisConstraint.Y      => new Vector3(offset.X, offset.Y * scale, offset.Z),
            AxisConstraint.Z      => new Vector3(offset.X, offset.Y, offset.Z * scale),
            AxisConstraint.LocalX => _centroid + ProjectOntoAxis(offset, GetLocalAxis(0)) * scale
                                               + offset - ProjectOntoAxis(offset, GetLocalAxis(0)),
            AxisConstraint.LocalY => _centroid + ProjectOntoAxis(offset, GetLocalAxis(1)) * scale
                                               + offset - ProjectOntoAxis(offset, GetLocalAxis(1)),
            AxisConstraint.LocalZ => _centroid + ProjectOntoAxis(offset, GetLocalAxis(2)) * scale
                                               + offset - ProjectOntoAxis(offset, GetLocalAxis(2)),
            _ => offset * scale
        };
    }

    // ── Rotate ────────────────────────────────────────────────────────────

    private void ApplyRotate(Vector2 mousePos, Matrix viewProj, Vector2 viewportSize)
    {
        // Project centroid to screen space
        var clip       = Vector4.Transform(new Vector4(_centroid, 1f), viewProj);
        var ndc        = clip / clip.W;
        var screenCx   = (ndc.X * 0.5f + 0.5f) * viewportSize.X;
        var screenCy   = (1f - (ndc.Y * 0.5f + 0.5f)) * viewportSize.Y;
        var screenC    = new Vector2(screenCx, screenCy);

        var prev       = _prevMousePos - screenC;
        var curr       = mousePos      - screenC;
        if (prev.LengthSquared() < 1f || curr.LengthSquared() < 1f) return;

        var angleDelta = MathF.Atan2(curr.Y, curr.X) - MathF.Atan2(prev.Y, prev.X);
        _angleAccumulated += angleDelta;

        var rotAxis    = GetRotationAxis(viewProj);
        var rot        = Quaternion.RotationAxis(rotAxis, _angleAccumulated);

        foreach (var v in _targets)
        {
            var offset = _beforeSnapshot[v] - _centroid;
            var rotated = Vector3.Transform(offset, rot);
            v.Position  = _centroid + rotated;
        }
    }

    private Vector3 GetRotationAxis(Matrix viewProj)
    {
        // Extract camera forward from the view portion (upper-left 3×3 of view matrix)
        // viewProj = view * proj; we approximate camera-forward from viewProj Z column
        var camForward = new Vector3(-viewProj.M13, -viewProj.M23, -viewProj.M33);
        return Constraint switch
        {
            AxisConstraint.X      or AxisConstraint.LocalX => Vector3.UnitX,
            AxisConstraint.Y      or AxisConstraint.LocalY => Vector3.UnitY,
            AxisConstraint.Z      or AxisConstraint.LocalZ => Vector3.UnitZ,
            _                                              => Vector3.Normalize(camForward)
        };
    }

    // ── Numeric value override ─────────────────────────────────────────────

    private void ApplyNumericValue(Matrix viewProj)
    {
        if (!float.TryParse(_numericInput, out var value)) return;

        if (Type == TransformType.Translate)
        {
            var axis = ConstraintToWorldAxis();
            foreach (var v in _targets)
                v.Position = _beforeSnapshot[v] + axis * value;
        }
        else if (Type == TransformType.Scale)
        {
            var scale = MathF.Max(value, 0.001f);
            foreach (var v in _targets)
            {
                var offset = _beforeSnapshot[v] - _centroid;
                v.Position = _centroid + ConstrainScale(offset, scale);
            }
        }
        else // Rotate
        {
            var radians = value * MathF.PI / 180f;
            var axis    = GetRotationAxis(viewProj);
            var rot     = Quaternion.RotationAxis(axis, radians);
            foreach (var v in _targets)
            {
                var offset  = _beforeSnapshot[v] - _centroid;
                v.Position  = _centroid + Vector3.Transform(offset, rot);
            }
        }

        _system.InvalidateGeometry();
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private Vector3 ConstraintToWorldAxis()
    {
        return Constraint switch
        {
            AxisConstraint.X or AxisConstraint.LocalX => Vector3.UnitX,
            AxisConstraint.Y or AxisConstraint.LocalY => Vector3.UnitY,
            AxisConstraint.Z or AxisConstraint.LocalZ => Vector3.UnitZ,
            _                                         => Vector3.UnitX
        };
    }

    private Vector3 GetLocalAxis(int index)
    {
        // Local axes are world axes unless a mesh transform is stored.
        // For now, fall back to world axes (no mesh-level transform matrix in IGeometryMesh).
        return index switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
    }

    private static Vector3 ProjectOntoAxis(Vector3 v, Vector3 axis)
        => axis * Vector3.Dot(v, axis);
}
```

- [ ] **Step 4: Run tests — confirm pass**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "TransformSessionTests"
```
Expected: All 3 pass.

- [ ] **Step 5: Build**

```
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 6: Commit**

```bash
git add src/Fluint.Editor.Base/Transform/TransformSession.cs \
        tests/Fluint.Implementation.Geometry.Tests/TransformTests.cs
git commit -m "feat: implement TransformSession with translate/scale/rotate and numeric input"
```

---

## Task 6: TransformTool

**Files:**
- Create: `src/Fluint.Editor.Base/Tools/TransformTool.cs`

`TransformTool` owns the active `TransformSession?` (null when idle). It routes all keyboard input via `OnTick` and supplies the viewport's view×proj matrix to `Update`.

- [ ] **Step 1: Create TransformTool.cs**

```csharp
// src/Fluint.Editor.Base/Tools/TransformTool.cs
using System;
using Fluint.Editor.Base.Transform;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools;

public class TransformTool : ITool
{
    private sealed class TransformToolState : IState
    {
        public TransformSession Session;
    }

    private readonly IGeometrySystem _system;
    private readonly IUndoStack      _undoStack;

    public TransformTool(ModulePacket packet)
    {
        _system    = packet.GetSingleton<IGeometrySystem>();
        _undoStack = packet.GetSingleton<IUndoStack>();
    }

    public void Begin(IViewportContext context)
    {
        context.AddState(new TransformToolState());
        context.OnTick += OnTick;
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext ctx || !ctx.Focused) return;

        var input    = ctx.InputManager;
        var state    = ctx.GetState<TransformToolState>();
        var viewProj = ctx.Camera.GetViewMatrix() * ctx.Camera.GetProjectionMatrix();
        var vp       = ctx.Viewport;
        var vpSize   = new Vector2(vp.Width, vp.Height);
        var mouse    = input.MouseLocation;

        // ── Undo / Redo ───────────────────────────────────────────────────
        if (input.IsKeyPressed(Key.LeftControl))
        {
            if (input.IsKeyPressed(Key.LeftShift) && input.WasKeyPressed(Key.Z))
            { _undoStack.Redo(); return; }
            if (input.WasKeyPressed(Key.Z))
            { _undoStack.Undo(); return; }
        }

        // ── Active session input ──────────────────────────────────────────
        if (state.Session != null)
        {
            var session = state.Session;

            // Axis constraints
            if (input.WasKeyPressed(Key.X)) session.SetConstraint(AxisConstraint.X);
            if (input.WasKeyPressed(Key.Y)) session.SetConstraint(AxisConstraint.Y);
            if (input.WasKeyPressed(Key.Z)) session.SetConstraint(AxisConstraint.Z);

            // Numeric input
            for (var k = Key.D0; k <= Key.D9; k++)
                if (input.WasKeyPressed(k)) session.AppendNumericInput((char)('0' + (k - Key.D0)));
            if (input.WasKeyPressed(Key.Minus))     session.AppendNumericInput('-');
            if (input.WasKeyPressed(Key.Period))    session.AppendNumericInput('.');
            if (input.WasKeyPressed(Key.Backspace)) session.AppendNumericInput('\b');

            // Confirm / cancel
            if (input.WasKeyPressed(Key.Enter) || input.WasMouseButtonPressed(MouseButton.Left))
            {
                session.Confirm();
                state.Session = null;
                return;
            }
            if (input.WasKeyPressed(Key.Escape) || input.WasMouseButtonPressed(MouseButton.Right))
            {
                session.Cancel();
                state.Session = null;
                return;
            }

            session.Update(input.MouseMovementDelta, viewProj, vpSize, mouse);
            return;
        }

        // ── Start new session ─────────────────────────────────────────────
        if (input.WasKeyPressed(Key.G) || input.WasKeyPressed(Key.T))
            state.Session = new TransformSession(TransformType.Translate, AxisConstraint.Free, _system, _undoStack);
        else if (input.WasKeyPressed(Key.S))
            state.Session = new TransformSession(TransformType.Scale, AxisConstraint.Free, _system, _undoStack);
        else if (input.WasKeyPressed(Key.R))
            state.Session = new TransformSession(TransformType.Rotate, AxisConstraint.Free, _system, _undoStack);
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
git add src/Fluint.Editor.Base/Tools/TransformTool.cs
git commit -m "feat: add TransformTool with G/S/R, axis constraints, numeric input, undo"
```

---

## Task 7: TransformHUD

**Files:**
- Create: `src/Fluint.Editor.Base/UI/TransformHUD.cs`

Shows `[TRANSLATE]  X  |  1.500` in the bottom-left of the viewport when a session is active. Requires ImGui.NET.

- [ ] **Step 1: Create TransformHUD.cs**

```csharp
// src/Fluint.Editor.Base/UI/TransformHUD.cs
using System;
using System.Numerics;
using Fluint.Editor.Base.Transform;
using Fluint.Layer.Editor.Transform;
using ImGuiNET;

namespace Fluint.Editor.Base.UI;

public static class TransformHUD
{
    public static void Draw(TransformSession session, System.Numerics.Vector2 viewportPos,
                            System.Numerics.Vector2 viewportSize)
    {
        if (session == null) return;

        var hudPos = new System.Numerics.Vector2(
            viewportPos.X + 10f,
            viewportPos.Y + viewportSize.Y - 40f
        );

        ImGui.SetNextWindowPos(hudPos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(300, 30), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.6f);

        var flags = ImGuiWindowFlags.NoDecoration
                  | ImGuiWindowFlags.NoInputs
                  | ImGuiWindowFlags.NoNav
                  | ImGuiWindowFlags.NoMove
                  | ImGuiWindowFlags.NoBringToDisplayFront;

        if (!ImGui.Begin("##TransformHUD", flags)) { ImGui.End(); return; }

        var typeLabel = session.Type switch
        {
            TransformType.Translate => "TRANSLATE",
            TransformType.Scale     => "SCALE",
            TransformType.Rotate    => "ROTATE",
            _                       => "?"
        };

        var axisLabel = session.Constraint switch
        {
            AxisConstraint.X      => "X",
            AxisConstraint.Y      => "Y",
            AxisConstraint.Z      => "Z",
            AxisConstraint.LocalX => "LX",
            AxisConstraint.LocalY => "LY",
            AxisConstraint.LocalZ => "LZ",
            _                     => "—"
        };

        var valueLabel = string.IsNullOrEmpty(session.NumericInput)
            ? string.Empty
            : session.NumericInput;

        ImGui.TextColored(new System.Numerics.Vector4(1, 1, 0.4f, 1), $"[{typeLabel}]");
        ImGui.SameLine();
        ImGui.TextColored(new System.Numerics.Vector4(0.4f, 0.8f, 1f, 1), axisLabel);
        if (!string.IsNullOrEmpty(valueLabel))
        {
            ImGui.SameLine();
            ImGui.Text("|");
            ImGui.SameLine();
            ImGui.Text(valueLabel);
        }

        ImGui.End();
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
git add src/Fluint.Editor.Base/UI/TransformHUD.cs
git commit -m "feat: add TransformHUD ImGui overlay"
```

---

## Task 8: Wire TransformTool + TransformHUD into ViewportRenderer

**Files:**
- Modify: `src/Fluint.Editor.Base/ViewportRenderer.cs`

`ViewportRenderer` already wires tools and renderers. `TransformTool` gets added alongside `CameraTool`; `TransformHUD.Draw` gets called in the ImGui render pass.

- [ ] **Step 1: Find tool wiring in ViewportRenderer.cs**

Search for where `CameraTool` or `ITool` is instantiated in `ViewportRenderer.cs`. The constructor likely calls `Begin` on each tool. Add `TransformTool` the same way.

- [ ] **Step 2: Add TransformTool wiring**

Wherever `CameraTool` is registered with a context, add:

```csharp
var transformTool = _packet.CreateScoped<TransformTool>();
transformTool.Begin(context);
```

If tools are stored in a list and iterated, add `TransformTool` to that list.

- [ ] **Step 3: Add TransformHUD.Draw call**

In the ImGui render pass (after `ImGui.Begin` for the viewport window), add:

```csharp
var state = context.GetState<TransformTool.TransformToolState>();
// Note: TransformToolState is private — expose CurrentSession via a property on TransformTool instead
```

Because `TransformToolState` is `private sealed`, add a public property to `TransformTool`:

```csharp
// Add to TransformTool.cs:
public TransformSession CurrentSession(IViewportContext ctx)
    => ctx.GetState<TransformToolState>().Session;
```

Then in `ViewportRenderer.Render()` inside the ImGui block:

```csharp
var vpPos  = new System.Numerics.Vector2(ImGui.GetWindowPos().X, ImGui.GetWindowPos().Y);
var vpSize = new System.Numerics.Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetContentRegionAvail().Y);
TransformHUD.Draw(_transformTool.CurrentSession(context), vpPos, vpSize);
```

Where `_transformTool` is a field set during initialization.

- [ ] **Step 4: Build full solution**

```
dotnet build Fluint.sln
```
Expected: Build succeeded.

- [ ] **Step 5: Run all tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/
```
Expected: All tests pass.

- [ ] **Step 6: Commit**

```bash
git add src/Fluint.Editor.Base/ViewportRenderer.cs \
        src/Fluint.Editor.Base/Tools/TransformTool.cs
git commit -m "feat: wire TransformTool and TransformHUD into ViewportRenderer"
```
