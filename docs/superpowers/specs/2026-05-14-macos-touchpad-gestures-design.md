# macOS Touchpad Gestures for Camera Control

**Date:** 2026-05-14  
**Scope:** Pinch-to-zoom, two-finger pan, two-finger twist orbit for the editor camera

---

## Overview

Add native macOS trackpad gesture support to the editor camera. Three gestures are supported: pinch (zoom), two-finger drag (pan), two-finger twist (orbit/roll). The feature is isolated behind an interface so non-macOS platforms compile and run without changes.

---

## Architecture

### New files

```
Fluint.Layer/Input/
  IGestureManager.cs       — scoped IModule interface
  GestureSnapshot.cs       — per-frame delta struct

Fluint.Input.Base/
  MacOSGestureManager.cs   — P/Invoke implementation (macOS only)
  NullGestureManager.cs    — zero-delta no-op (Windows / Linux)

Modified:
  Fluint.Editor.Base/Viewport/ViewportContext.cs
  Fluint.Editor.Base/Tools/CameraTool.cs
```

### Interface

```csharp
[Initialization(InitializationMethod.Scoped)]
public interface IGestureManager : IModule
{
    GestureSnapshot Snapshot { get; }
    void Load(IWindowProvider provider);
    void Update();
}

public struct GestureSnapshot
{
    public float  MagnificationDelta;   // pinch — positive = zoom in
    public float  RotationDelta;        // radians — from NSRotationGestureRecognizer
    public Vector2 PanDelta;            // screen-space pixels
}
```

---

## macOS P/Invoke Wiring

### Getting the NSView

```
IWindowProvider.NativeWindow.Handle  →  GLFW window ptr
glfwGetCocoaWindow(glfwPtr)          →  NSWindow ptr     [libglfw.3.dylib]
objc_msgSend(nsWindow, "contentView") →  NSView ptr
```

### ObjC delegate class

`MacOSGestureManager.Load()` uses `objc_allocateClassPair` to create a new `NSObject` subclass `FluintGestureDelegate` at runtime. Three C# static methods are registered as ObjC selectors via `class_addMethod` + `Marshal.GetFunctionPointerForDelegate`:

| Selector | Recognizer |
|---|---|
| `handleMagnify:` | `NSMagnificationGestureRecognizer` |
| `handleRotate:` | `NSRotationGestureRecognizer` |
| `handlePan:` | `NSPanGestureRecognizer` (numberOfTouchesRequired = 2) |

Method type encoding: `"v@:@"` (void, self, selector, gesture recognizer arg).

Each recognizer is created with `alloc/initWithTarget:action:` pointing at the delegate instance, then added to the NSView via `addGestureRecognizer:`.

### Delta accumulation

Each callback reads the recognizer's current value, adds it to a `float` accumulator via `Interlocked.Exchange`, then resets the recognizer value to `0` to receive incremental deltas. `Update()` drains all three accumulators into `Snapshot` and zeroes them. `CameraTool` reads only `GestureSnapshot` — no P/Invoke in game logic.

---

## Platform Isolation

`MacOSGestureManager` carries a `[Module(OperatingSystem = "OSX")]` guard — the same attribute pattern used by GL vs D3D backend selection. The module manifest picks `NullGestureManager` on Windows and Linux. No `#if` directives in shared code.

---

## Gesture → Camera Mapping

| Gesture | Perspective | Orthographic |
|---|---|---|
| Pinch | `Fov = Clamp(Fov - magnDelta × 0.5, 10°, 120°)` | `Zoom = Clamp(Zoom - magnDelta × 0.5, 0.01, 100)` |
| Two-finger drag | `Position += Right × -panX × 0.01 + Up × panY × 0.01` | same |
| Two-finger twist | `Yaw += rotDelta × (180/π) × 0.5`, then `UpdateVectors()` | rotate `Up` vector in-plane by `rotDelta` |

---

## ViewportContext Changes

`Start()` creates `GestureManager` via `packet.CreateScoped<IGestureManager>()` and calls `Load(windowProvider)`.  
`Update()` calls `GestureManager.Update()` before firing `OnTick`.  
`GestureManager` is exposed as a public property so tools can read it.

---

## CameraTool Changes

A gesture block is added to `ViewportOnTick`, guarded only by `ViewportContext.Focused`. It runs independently of the Space-held keyboard camera mode — the two input paths do not conflict.

```
snapshot = context.GestureManager.Snapshot

Pinch:  adjust Fov or Zoom (clamped)
Pan:    translate Position along Right and Up axes
Twist:  update Yaw (perspective) or rotate Up vector (orthographic)
        call Camera.UpdateVectors() after any angle change
```

The existing mouse-drag rotation block is untouched.

---

## What Is Not In Scope

- Gesture support on Windows or Linux
- Momentum / inertia after gesture release
- Sketch tool gesture interactions
- Configurable gesture sensitivity
