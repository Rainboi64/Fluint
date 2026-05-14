# macOS Touchpad Gestures Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add native macOS pinch-to-zoom, two-finger pan, and two-finger twist orbit to the editor camera via AppKit gesture recognizers.

**Architecture:** A new `IGestureManager` interface sits alongside `IInputManager` in the Fluint.Layer.Input namespace. `GestureManager` in Fluint.Input.Base implements it using P/Invoke to the ObjC runtime — registering a delegate class with three gesture recognizers on the GLFW NSView. On non-macOS platforms `Load()` returns early and `Snapshot` always yields zeroes. `CameraTool` reads a `GestureSnapshot` struct each frame; no P/Invoke leaks into game logic.

**Tech Stack:** C# / .NET 6, ObjC runtime P/Invoke (`/usr/lib/libobjc.A.dylib`), GLFW (`libglfw.3.dylib`), OpenTK 4.7.7, AppKit (NSMagnificationGestureRecognizer, NSRotationGestureRecognizer, NSPanGestureRecognizer).

---

## File Map

| Action | Path | Responsibility |
|--------|------|---------------|
| Create | `src/Fluint.Layer/Input/GestureSnapshot.cs` | Per-frame delta struct |
| Create | `src/Fluint.Layer/Input/IGestureManager.cs` | Scoped IModule interface |
| Modify | `src/Fluint.Layer/Graphics/API/IWindowProvider.cs` | Add `NativeWindowHandle` |
| Modify | `src/Fluint.Graphics.API.GLCommon/Windowing/GLWindowProvider.cs` | Implement `NativeWindowHandle` |
| Modify | `src/Fluint.Layer/Windowing/IWindow.cs` | Add `GestureManager` property |
| Modify | `src/Fluint.Windowing.Base/Window.cs` | Create + load GestureManager in SetProvider |
| Modify | `src/Fluint.Layer/Editor/Viewport/IViewportContext.cs` | Add `GestureManager` property |
| Modify | `src/Fluint.Editor.Base/Viewport/ViewportContext.cs` | Assign + update GestureManager |
| Create | `src/Fluint.Input.Base/GestureManager.cs` | ObjC P/Invoke implementation |
| Modify | `src/Fluint.Editor.Base/Tools/CameraTool.cs` | Read snapshot, apply to camera |

---

## Task 1: GestureSnapshot struct

**Files:**
- Create: `src/Fluint.Layer/Input/GestureSnapshot.cs`

- [ ] **Step 1: Create the file**

```csharp
//
// GestureSnapshot.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Input;

public struct GestureSnapshot
{
    public float MagnificationDelta;  // pinch — positive = zoom in
    public float RotationDelta;       // radians — from NSRotationGestureRecognizer
    public Vector2 PanDelta;          // screen-space pixels
}
```

- [ ] **Step 2: Build to verify**

```bash
~/.dotnet/dotnet build src/Fluint.Layer/Fluint.Layer.csproj
```

Expected: `Build succeeded.`

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Layer/Input/GestureSnapshot.cs
git commit -m "feat: add GestureSnapshot struct to Layer"
```

---

## Task 2: IGestureManager interface

**Files:**
- Create: `src/Fluint.Layer/Input/IGestureManager.cs`

- [ ] **Step 1: Create the file**

```csharp
//
// IGestureManager.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Graphics.API;

namespace Fluint.Layer.Input;

[Initialization(InitializationMethod.Scoped)]
public interface IGestureManager : IModule
{
    GestureSnapshot Snapshot { get; }
    void Load(IWindowProvider provider);
    void Update();
}
```

- [ ] **Step 2: Build**

```bash
~/.dotnet/dotnet build src/Fluint.Layer/Fluint.Layer.csproj
```

Expected: `Build succeeded.`

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Layer/Input/IGestureManager.cs
git commit -m "feat: add IGestureManager interface"
```

---

## Task 3: NativeWindowHandle on IWindowProvider

**Files:**
- Modify: `src/Fluint.Layer/Graphics/API/IWindowProvider.cs`
- Modify: `src/Fluint.Graphics.API.GLCommon/Windowing/GLWindowProvider.cs`

The gesture manager needs the platform-native window handle (NSWindow pointer on macOS). `IWindowProvider` already exposes `NativeKeyboardObject` and `NativeMouseObject` as opaque objects — we add a typed `IntPtr` for the native window.

- [ ] **Step 1: Add property to IWindowProvider**

In `src/Fluint.Layer/Graphics/API/IWindowProvider.cs`, add after `NativeMouseObject`:

```csharp
    public IntPtr NativeWindowHandle
    {
        get;
    }
```

The full interface now has `NativeKeyboardObject`, `NativeMouseObject`, and `NativeWindowHandle`.

- [ ] **Step 2: Implement in GlWindowProvider**

In `src/Fluint.Graphics.API.GLCommon/Windowing/GLWindowProvider.cs`, add after the `NativeMouseObject` property (line 114):

```csharp
    public unsafe IntPtr NativeWindowHandle
    {
        get
        {
            if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(
                    System.Runtime.InteropServices.OSPlatform.OSX))
                return IntPtr.Zero;
            return (IntPtr)GLFW.GetCocoaWindow(WindowPtr);
        }
    }
```

Add `using System.Runtime.InteropServices;` to the top of `GLWindowProvider.cs` if not already present.

- [ ] **Step 3: Implement stub in any other IWindowProvider implementations**

Check for other implementations:

```bash
grep -r "IWindowProvider" /Users/yaman/Developer/Fluint/src --include="*.cs" -l | grep -v "Layer\|obj\|bin"
```

For any non-GLCommon implementations found, add `public IntPtr NativeWindowHandle => IntPtr.Zero;`.

- [ ] **Step 4: Build**

```bash
~/.dotnet/dotnet build src/Fluint.Graphics.API.GLCommon/Fluint.Graphics.API.GLCommon.csproj
```

Expected: `Build succeeded.`

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Layer/Graphics/API/IWindowProvider.cs \
        src/Fluint.Graphics.API.GLCommon/Windowing/GLWindowProvider.cs
git commit -m "feat: add NativeWindowHandle to IWindowProvider"
```

---

## Task 4: Thread GestureManager through IWindow and Window

**Files:**
- Modify: `src/Fluint.Layer/Windowing/IWindow.cs`
- Modify: `src/Fluint.Windowing.Base/Window.cs`

This mirrors exactly how `InputManager` is threaded — created in `SetProvider`, exposed as a property.

- [ ] **Step 1: Add GestureManager to IWindow**

In `src/Fluint.Layer/Windowing/IWindow.cs`, add after the `InputManager` property (after line 22):

```csharp
    public IGestureManager GestureManager
    {
        get;
    }
```

Add `using Fluint.Layer.Input;` to the top of `IWindow.cs` — it already imports `Fluint.Layer.Input` for `IInputManager`, so this is already present.

- [ ] **Step 2: Add GestureManager to Window**

In `src/Fluint.Windowing.Base/Window.cs`, add after the `InputManager` property (after line 99):

```csharp
    public IGestureManager GestureManager
    {
        get;
        private set;
    }
```

- [ ] **Step 3: Create and load GestureManager in SetProvider**

In `src/Fluint.Windowing.Base/Window.cs`, update `SetProvider` (currently lines 202–208) to:

```csharp
    public void SetProvider(in IWindowProvider provider)
    {
        _provider = provider;

        InputManager = _packet.CreateScoped<IInputManager>();
        InputManager.Load(provider);

        GestureManager = _packet.CreateScoped<IGestureManager>();
        GestureManager.Load(provider);
    }
```

- [ ] **Step 4: Build**

```bash
~/.dotnet/dotnet build src/Fluint.Windowing.Base/Fluint.Windowing.Base.csproj
```

Expected: `Build succeeded.` (will fail until Task 5 adds the implementation — that's expected and fine for now since `IGestureManager` has `[Initialization(Scoped)]` and no implementation yet)

Actually, build will fail at runtime, not compile time. Compile should pass.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Layer/Windowing/IWindow.cs \
        src/Fluint.Windowing.Base/Window.cs
git commit -m "feat: thread IGestureManager through IWindow and Window"
```

---

## Task 5: Thread GestureManager through IViewportContext and ViewportContext

**Files:**
- Modify: `src/Fluint.Layer/Editor/Viewport/IViewportContext.cs`
- Modify: `src/Fluint.Editor.Base/Viewport/ViewportContext.cs`

- [ ] **Step 1: Add GestureManager to IViewportContext**

In `src/Fluint.Layer/Editor/Viewport/IViewportContext.cs`, add after the `InputManager` property (after line 26) and add `using Fluint.Layer.Input;`:

```csharp
    IGestureManager GestureManager
    {
        get;
    }
```

- [ ] **Step 2: Add GestureManager property to ViewportContext**

In `src/Fluint.Editor.Base/Viewport/ViewportContext.cs`, add after the `InputManager` property block (after line 46):

```csharp
    public IGestureManager GestureManager
    {
        get;
        private set;
    }
```

- [ ] **Step 3: Assign GestureManager in Start()**

In `ViewportContext.Start()`, after line 100 (`InputManager = UIContext.Window.InputManager;`), add:

```csharp
        GestureManager = UIContext.Window.GestureManager;
```

- [ ] **Step 4: Call GestureManager.Update() in Update()**

In `ViewportContext.Update()`, update the method (currently lines 110–113) to:

```csharp
    public void Update()
    {
        GestureManager.Update();
        OnTick?.Invoke(this, new TickEventArgs(UIContext.Window.FrameTime));
        _viewportRenderer.Render();
    }
```

- [ ] **Step 5: Build**

```bash
~/.dotnet/dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```

Expected: `Build succeeded.`

- [ ] **Step 6: Commit**

```bash
git add src/Fluint.Layer/Editor/Viewport/IViewportContext.cs \
        src/Fluint.Editor.Base/Viewport/ViewportContext.cs
git commit -m "feat: thread IGestureManager through IViewportContext"
```

---

## Task 6: GestureManager — P/Invoke implementation

**Files:**
- Create: `src/Fluint.Input.Base/GestureManager.cs`

This is the core of the feature. `GestureManager` uses the ObjC runtime to create a delegate class, attach three NSGestureRecognizers to the GLFW NSView, and accumulate deltas into thread-safe floats that `Update()` drains each frame.

- [ ] **Step 1: Create GestureManager.cs**

```csharp
//
// GestureManager.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Input.Base;

public class GestureManager : IGestureManager
{
    // ── ObjC runtime ────────────────────────────────────────────────────────

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjcGetClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr Sel(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_allocateClassPair")]
    private static extern IntPtr ObjcAllocateClassPair(IntPtr superclass, string name, int extra);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_registerClassPair")]
    private static extern void ObjcRegisterClassPair(IntPtr cls);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "class_addMethod")]
    private static extern bool ClassAddMethod(IntPtr cls, IntPtr sel, IntPtr imp, string types);

    // objc_msgSend variants — same native entry point, different C# signatures
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr r, IntPtr s);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr r, IntPtr s, IntPtr a1);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr r, IntPtr s, IntPtr a1, IntPtr a2);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr r, IntPtr s, IntPtr a1, IntPtr a2, IntPtr a3);

    // double-returning send (ARM64: same entry point is fine)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern double SendD(IntPtr r, IntPtr s);

    // void send with double arg (for setMagnification:/setRotation:)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendVD(IntPtr r, IntPtr s, double v);

    // CGPoint-returning send (translationInView:) — ARM64 returns in v0/v1
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern CGPoint SendCGPoint(IntPtr r, IntPtr s, IntPtr view);

    // void send with CGPoint + IntPtr (setTranslation:inView:)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendVCGPointPtr(IntPtr r, IntPtr s, CGPoint p, IntPtr view);

    // NSInteger arg (numberOfTouchesRequired:)
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void SendVPtr(IntPtr r, IntPtr s, IntPtr nsi);

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint { public double X; public double Y; }

    // ── Callback delegate type ───────────────────────────────────────────────
    // ObjC method signature: (id self, SEL _cmd, id recognizer)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GestureCallback(IntPtr self, IntPtr sel, IntPtr recognizer);

    // ── Accumulators (written from AppKit thread, drained on main thread) ───
    private float _magnification;
    private float _rotation;
    private float _panX;
    private float _panY;
    private bool _enabled;

    // Hold delegates in fields to prevent GC collection
    private GestureCallback _magnifyDelegate;
    private GestureCallback _rotateDelegate;
    private GestureCallback _panDelegate;

    public GestureSnapshot Snapshot { get; private set; }

    // ── IGestureManager ──────────────────────────────────────────────────────

    public void Load(IWindowProvider provider)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return;

        var nsWindow = provider.NativeWindowHandle;
        if (nsWindow == IntPtr.Zero) return;

        var nsView = Send(nsWindow, Sel("contentView"));
        if (nsView == IntPtr.Zero) return;

        // Create the delegate class once per process (AllocateClassPair returns
        // IntPtr.Zero if the class name already exists — safe on hot reload)
        var nsObjectClass = ObjcGetClass("NSObject");
        var delegateClass = ObjcAllocateClassPair(nsObjectClass, "FluintGestureDelegate", 0);
        if (delegateClass == IntPtr.Zero) return;

        // Root the delegates in fields before passing pointers to the ObjC runtime
        _magnifyDelegate = OnMagnify;
        _rotateDelegate  = OnRotate;
        _panDelegate     = OnPan;

        // type encoding "v@:@" = void return, id self, SEL _cmd, id arg
        ClassAddMethod(delegateClass, Sel("handleMagnify:"),
            Marshal.GetFunctionPointerForDelegate(_magnifyDelegate), "v@:@");
        ClassAddMethod(delegateClass, Sel("handleRotate:"),
            Marshal.GetFunctionPointerForDelegate(_rotateDelegate), "v@:@");
        ClassAddMethod(delegateClass, Sel("handlePan:"),
            Marshal.GetFunctionPointerForDelegate(_panDelegate), "v@:@");

        ObjcRegisterClassPair(delegateClass);

        var delegateInstance = Send(Send(delegateClass, Sel("alloc")), Sel("init"));

        AttachRecognizer(nsView, delegateInstance,
            "NSMagnificationGestureRecognizer", "handleMagnify:");
        AttachRecognizer(nsView, delegateInstance,
            "NSRotationGestureRecognizer", "handleRotate:");
        AttachPanRecognizer(nsView, delegateInstance);

        _enabled = true;
    }

    public void Update()
    {
        if (!_enabled)
        {
            Snapshot = default;
            return;
        }

        Snapshot = new GestureSnapshot
        {
            MagnificationDelta = Interlocked.Exchange(ref _magnification, 0f),
            RotationDelta      = Interlocked.Exchange(ref _rotation, 0f),
            PanDelta           = new Vector2(
                Interlocked.Exchange(ref _panX, 0f),
                Interlocked.Exchange(ref _panY, 0f))
        };
    }

    // ── Private helpers ──────────────────────────────────────────────────────

    private static void AttachRecognizer(IntPtr view, IntPtr target,
        string className, string action)
    {
        var cls = ObjcGetClass(className);
        var recognizer = Send(
            Send(cls, Sel("alloc")),
            Sel("initWithTarget:action:"),
            target,
            Sel(action));
        Send(view, Sel("addGestureRecognizer:"), recognizer);
    }

    private static void AttachPanRecognizer(IntPtr view, IntPtr target)
    {
        var cls = ObjcGetClass("NSPanGestureRecognizer");
        var recognizer = Send(
            Send(cls, Sel("alloc")),
            Sel("initWithTarget:action:"),
            target,
            Sel("handlePan:"));
        // Require exactly 2 fingers
        SendVPtr(recognizer, Sel("setNumberOfTouchesRequired:"), (IntPtr)2);
        Send(view, Sel("addGestureRecognizer:"), recognizer);
    }

    // ── Gesture callbacks (called from AppKit thread) ────────────────────────

    private void OnMagnify(IntPtr self, IntPtr sel, IntPtr recognizer)
    {
        var delta = (float)SendD(recognizer, Sel("magnification"));
        // Reset so each callback gives an incremental delta, not cumulative
        SendVD(recognizer, Sel("setMagnification:"), 0.0);
        AddToAccumulator(ref _magnification, delta);
    }

    private void OnRotate(IntPtr self, IntPtr sel, IntPtr recognizer)
    {
        var delta = (float)SendD(recognizer, Sel("rotation"));
        SendVD(recognizer, Sel("setRotation:"), 0.0);
        AddToAccumulator(ref _rotation, delta);
    }

    private void OnPan(IntPtr self, IntPtr sel, IntPtr recognizer)
    {
        var translation = SendCGPoint(recognizer, Sel("translationInView:"), IntPtr.Zero);
        // Reset translation so next callback gives incremental delta
        SendVCGPointPtr(recognizer, Sel("setTranslation:inView:"),
            new CGPoint { X = 0, Y = 0 }, IntPtr.Zero);
        AddToAccumulator(ref _panX, (float)translation.X);
        AddToAccumulator(ref _panY, (float)translation.Y);
    }

    // Thread-safe float add via CAS loop
    private static void AddToAccumulator(ref float field, float delta)
    {
        float current, updated;
        do
        {
            current = field;
            updated = current + delta;
        } while (Interlocked.CompareExchange(ref field, updated, current) != current);
    }
}
```

- [ ] **Step 2: Build**

```bash
~/.dotnet/dotnet build src/Fluint.Input.Base/Fluint.Input.Base.csproj
```

Expected: `Build succeeded.`

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Input.Base/GestureManager.cs
git commit -m "feat: add macOS GestureManager with ObjC P/Invoke"
```

---

## Task 7: CameraTool gesture handling

**Files:**
- Modify: `src/Fluint.Editor.Base/Tools/CameraTool.cs`

Add a gesture block to `ViewportOnTick`. It runs every frame when the viewport is focused, independent of the existing Space-held keyboard camera block.

- [ ] **Step 1: Add gesture handling to ViewportOnTick**

In `src/Fluint.Editor.Base/Tools/CameraTool.cs`, update `ViewportOnTick` to add the gesture block after the early `!context.Focused` return (after line 48) and before the existing `BindingsManager.Get("MOVE_CAMERA")` check:

```csharp
    private void ViewportOnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext context)
        {
            return;
        }

        if (!context.Focused)
        {
            return;
        }

        var state = context.GetState<CameraToolState>();

        // ── Gesture camera control (trackpad, always active when focused) ──
        var gesture = context.GestureManager.Snapshot;

        if (gesture.MagnificationDelta != 0f)
        {
            if (context.Camera.ProjectionMode == ProjectionMode.Orthogonal)
            {
                context.Camera.Zoom = Math.Clamp(
                    context.Camera.Zoom - gesture.MagnificationDelta * 0.5f,
                    0.01f, 100f);
            }
            else
            {
                context.Camera.Fov = Math.Clamp(
                    context.Camera.Fov - gesture.MagnificationDelta * 0.5f,
                    10f, 120f);
            }
        }

        if (gesture.PanDelta != Vector2.Zero)
        {
            context.Camera.Position +=
                context.Camera.Right * (-gesture.PanDelta.X * 0.01f) +
                context.Camera.Up    * ( gesture.PanDelta.Y * 0.01f);
        }

        if (gesture.RotationDelta != 0f)
        {
            context.Camera.Yaw += gesture.RotationDelta * (180f / MathF.PI) * 0.5f;
            context.Camera.UpdateVectors();
        }
        // ── End gesture block ─────────────────────────────────────────────

        state.MouseCapture.Update();
        const float camBoost = 0.1f;

        if (context.BindingsManager.Get("MOVE_CAMERA") != InputState.Repeat)
        {
            return;
        }

        context.Camera.Zoom -= context.InputManager.MouseScrollDelta.Y / 100f;

        if (context.InputManager.IsMouseButtonPressed(MouseButton.Button1))
        {
            state.MouseCapture.Capture();
            context.Camera.Pitch = state.MouseCapture.Y * camBoost;
            context.Camera.Yaw = state.MouseCapture.X * camBoost;
        }

        if (context.InputManager.WasKeyPressed(Key.K) && !context.InputManager.IsKeyPressed(Key.K))
        {
            context.Camera.ProjectionMode = context.Camera.ProjectionMode == ProjectionMode.Orthogonal
                ? ProjectionMode.Prespective
                : ProjectionMode.Orthogonal;
        }

        var boost = context.InputManager.IsKeyPressed(Key.LeftShift) ? 20f : 10f;
        var movementVec = Vector3.Zero;

        if (context.InputManager.IsKeyPressed(Key.W))
        {
            if (context.Camera.ProjectionMode == ProjectionMode.Orthogonal)
                movementVec -= context.Camera.Up;
            else
                movementVec -= context.Camera.Front;
        }

        if (context.InputManager.IsKeyPressed(Key.S))
        {
            if (context.Camera.ProjectionMode == ProjectionMode.Orthogonal)
                movementVec += context.Camera.Up;
            else
                movementVec += context.Camera.Front;
        }

        if (context.InputManager.IsKeyPressed(Key.A))
        {
            movementVec -= context.Camera.Right;
        }

        if (context.InputManager.IsKeyPressed(Key.D))
        {
            movementVec += context.Camera.Right;
        }

        context.Camera.Position += Vector3.Normalize(movementVec) * boost * (float)e.Time;
    }
```

Add `using System;` to the top of `CameraTool.cs` if not already present (needed for `Math.Clamp` and `MathF.PI`).

- [ ] **Step 2: Check Camera.UpdateVectors() is public**

```bash
grep -n "UpdateVectors" src/Fluint.Layer/Graphics/ICamera.cs src/Fluint.Graphics.Base/Camera.cs
```

If `UpdateVectors()` is not on the `ICamera` interface, add it:

In `src/Fluint.Layer/Graphics/ICamera.cs`, add:
```csharp
    void UpdateVectors();
```

- [ ] **Step 3: Build the full solution**

```bash
~/.dotnet/dotnet build Fluint.sln
```

Expected: `Build succeeded.` `0 Error(s)`

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Editor.Base/Tools/CameraTool.cs \
        src/Fluint.Layer/Graphics/ICamera.cs
git commit -m "feat: apply gesture snapshot to camera in CameraTool"
```

---

## Task 8: Full build + manual verification

- [ ] **Step 1: Build Release With Modules Setup**

```bash
~/.dotnet/dotnet msbuild Fluint.sln -property:Configuration="Release With Modules Setup"
```

Expected: `Build succeeded.`

- [ ] **Step 2: Run the editor**

```bash
cd output/release/AnyCPU && ~/.dotnet/dotnet Fluint.Editor.Runtime.dll --rebuild
```

Expected: Editor window opens. Log shows `[OpenGL46] Renderer: Apple M4`.

- [ ] **Step 3: Verify gestures**

Open the Camera viewport (Tools → Camera). With the viewport focused:

- **Pinch in/out** on the trackpad → viewport zooms in/out
- **Two-finger drag** → camera pans laterally
- **Two-finger twist** → camera rotates around the Y axis

- [ ] **Step 4: Final commit**

```bash
git add -A
git commit -m "feat: macOS touchpad gesture camera control"
```

---

## Notes

- `UpdateVectors()` recalculates `Camera.Front`, `Camera.Right`, and `Camera.Up` from `Pitch` and `Yaw`. It must be called after any `Yaw` change from the gesture block.
- The `FluintGestureDelegate` ObjC class is registered once per process. If `AllocateClassPair` returns `IntPtr.Zero` (name already taken on hot reload), `Load()` silently returns — gestures won't work until restart. This is acceptable for the current scope.
- On non-macOS, `GestureManager.Load()` returns immediately, `Snapshot` is always `default(GestureSnapshot)`, and all gesture deltas are zero. The camera is unaffected.
- `Camera.Zoom` and `Camera.Fov` are both clamped so the user can't accidentally zoom to zero or negative values.
