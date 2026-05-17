
# Selection, Transform & Gizmo — Sub-Project 3: ImGuizmo C# Port

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Port the translate/rotate/scale gizmo handles and view cube from ImGuizmo C++ to a clean C# implementation using `ImDrawListPtr`. Integrate with `TransformSession` from SP2.

**Architecture:** Three layers:
1. `ImGuizmoMath` — pure static math (world↔screen, ray intersections, screen factor). No ImGui, no engine dependencies.
2. `ImGuizmoHitTest` — ray/proximity tests per handle type, returns `GizmoHandle`.
3. `ImGuizmoRenderer` — draws handles to an `ImDrawListPtr`.

`TransformGizmo` orchestrates all three: computes centroid, runs hit-test, starts/updates `TransformSession` on drag, calls renderer. `ViewCubeRenderer` draws the orientation cube separately.

**Reference source:** `CedricGuillemet/ImGuizmo` — `src/ImGuizmo.h` and `src/ImGuizmo.cpp`. Key algorithms ported here are `Manipulate()`, `ViewManipulate()`, `ComputeContext()`, the per-operation `DrawXxx()` functions, and all hit-test proximity checks. Colors from `Style` defaults.

**Tech Stack:** C#, `ImGui.NET` (`ImDrawListPtr`, `ImGui.GetWindowDrawList()`), `Fluint.Layer.Mathematics` (`Matrix`, `Vector2/3/4`, `Quaternion`), existing `TransformSession` (SP2).

**Prerequisite:** SP1 + SP2 complete.

---

## File Map

| Path | Action | Responsibility |
|---|---|---|
| `src/Fluint.Editor.Base/Gizmos/ImGuizmo/GizmoHandle.cs` | Create | Enum: all handle identifiers |
| `src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoMath.cs` | Create | Pure math: WorldToScreen, ray intersection, screen factor |
| `src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoHitTest.cs` | Create | Per-handle proximity tests |
| `src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoRenderer.cs` | Create | Draw translate/rotate/scale handles |
| `src/Fluint.Editor.Base/Gizmos/TransformGizmo.cs` | Create | Orchestrate hit-test + session + render |
| `src/Fluint.Editor.Base/Gizmos/ViewCubeRenderer.cs` | Create | Orientation cube + face-click camera snap |
| `src/Fluint.Editor.Base/ViewportRenderer.cs` | Modify | Wire `TransformGizmo` + `ViewCubeRenderer` into ImGui pass |
| `tests/Fluint.Implementation.Geometry.Tests/ImGuizmoMathTests.cs` | Create | Math unit tests |

---

## Task 1: GizmoHandle enum

**Files:**
- Create: `src/Fluint.Editor.Base/Gizmos/ImGuizmo/GizmoHandle.cs`

- [ ] **Step 1: Create GizmoHandle.cs**

```csharp
// src/Fluint.Editor.Base/Gizmos/ImGuizmo/GizmoHandle.cs
namespace Fluint.Editor.Base.Gizmos.ImGuizmo;

public enum GizmoHandle
{
    None,
    TranslateX, TranslateY, TranslateZ,
    TranslateXY, TranslateXZ, TranslateYZ,
    TranslateScreen,
    RotateX, RotateY, RotateZ, RotateScreen,
    ScaleX, ScaleY, ScaleZ, ScaleXYZ
}
```

- [ ] **Step 2: Build**

```
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Editor.Base/Gizmos/ImGuizmo/GizmoHandle.cs
git commit -m "feat: add GizmoHandle enum"
```

---

## Task 2: ImGuizmoMath — core math primitives

**Files:**
- Create: `src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoMath.cs`
- Test: `tests/Fluint.Implementation.Geometry.Tests/ImGuizmoMathTests.cs`

These are direct ports of the internal helpers in `ImGuizmo.cpp`. All input/output uses `Fluint.Layer.Mathematics` types.

- [ ] **Step 1: Write failing tests**

```csharp
// tests/Fluint.Implementation.Geometry.Tests/ImGuizmoMathTests.cs
using System;
using Fluint.Editor.Base.Gizmos.ImGuizmo;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

public class ImGuizmoMathTests
{
    // Build an identity-ish VP for a camera at (0,0,5) looking at origin
    private static Matrix MakeVP()
    {
        var view = Matrix.LookAtRH(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY);
        var proj = Matrix.PerspectiveFovRH(MathF.PI / 3f, 1f, 0.1f, 100f);
        return view * proj;
    }

    [Fact]
    public void WorldToScreen_OriginMapsToViewportCenter()
    {
        var vp     = MakeVP();
        var vpSize = new Vector2(800, 600);
        var vpPos  = Vector2.Zero;
        var s      = ImGuizmoMath.WorldToScreen(Vector3.Zero, vp, vpPos, vpSize);
        Assert.Equal(400f, s.X, precision: 0);
        Assert.Equal(300f, s.Y, precision: 0);
    }

    [Fact]
    public void IntersectRayPlane_RayAlongZHitsXYPlane()
    {
        // Plane: z=0, normal=(0,0,1), d=0
        var plane = new Vector4(0, 0, 1, 0);
        var t = ImGuizmoMath.IntersectRayPlane(new Vector3(0, 0, 5), new Vector3(0, 0, -1), plane);
        Assert.Equal(5f, t, precision: 4);
    }

    [Fact]
    public void IntersectRayPlane_ParallelRay_ReturnsNegative()
    {
        var plane = new Vector4(0, 0, 1, 0);
        var t = ImGuizmoMath.IntersectRayPlane(new Vector3(0, 0, 1), new Vector3(1, 0, 0), plane);
        Assert.True(t < 0f);
    }

    [Fact]
    public void ComputeScreenFactor_IsPositive()
    {
        var sf = ImGuizmoMath.ComputeScreenFactor(Vector3.Zero, MakeVP(), new Vector2(800, 600));
        Assert.True(sf > 0f);
    }

    [Fact]
    public void PointOnSegment_ClampsToBothEnds()
    {
        var closest = ImGuizmoMath.PointOnSegment(new Vector2(-1, 0), new Vector2(0, 0), new Vector2(10, 0));
        Assert.Equal(0f, closest.X, precision: 4);
        Assert.Equal(0f, closest.Y, precision: 4);
    }
}
```

- [ ] **Step 2: Run failing tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "ImGuizmoMathTests"
```
Expected: FAIL — `ImGuizmoMath` not found.

- [ ] **Step 3: Create ImGuizmoMath.cs**

```csharp
// src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoMath.cs
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Gizmos.ImGuizmo;

/// <summary>
/// Pure static math helpers ported from ImGuizmo.cpp.
/// No ImGui, no engine dependencies — all types are Fluint.Layer.Mathematics.
/// </summary>
public static class ImGuizmoMath
{
    private const float GizmoSizeClipSpace = 0.1f;

    /// <summary>
    /// Projects a world-space position to viewport pixel coordinates.
    /// Equivalent to ImGuizmo's internal WorldToPos.
    /// </summary>
    public static Vector2 WorldToScreen(Vector3 worldPos, Matrix viewProj,
                                        Vector2 viewportPos, Vector2 viewportSize)
    {
        var clip = Vector4.Transform(new Vector4(worldPos, 1f), viewProj);
        if (MathF.Abs(clip.W) < float.Epsilon) return viewportPos + viewportSize * 0.5f;
        var ndc = new Vector2(clip.X / clip.W, clip.Y / clip.W);
        return new Vector2(
            (ndc.X * 0.5f + 0.5f) * viewportSize.X + viewportPos.X,
            (1f - (ndc.Y * 0.5f + 0.5f)) * viewportSize.Y + viewportPos.Y
        );
    }

    /// <summary>
    /// Computes the screen factor that scales world-unit gizmo elements to constant pixel size.
    /// Equivalent to ImGuizmo's ComputeContext / mScreenFactor.
    /// gizmoSizeClipSpace defaults to 0.1 (same as ImGuizmo).
    /// </summary>
    public static float ComputeScreenFactor(Vector3 worldOrigin, Matrix viewProj, Vector2 viewportSize,
                                            float gizmoSizeClipSpace = GizmoSizeClipSpace)
    {
        // Project origin and a unit-right offset to clip space, measure the clip-space distance
        var p0 = Vector4.Transform(new Vector4(worldOrigin,                       1f), viewProj);
        var p1 = Vector4.Transform(new Vector4(worldOrigin + new Vector3(1, 0, 0), 1f), viewProj);
        if (MathF.Abs(p0.W) < float.Epsilon) return 1f;
        p0 /= p0.W; p1 /= p1.W;

        float clipLen = new Vector2(p1.X - p0.X, p1.Y - p0.Y).Length();
        // Correct for non-square viewports
        float aspect = viewportSize.X / MathF.Max(viewportSize.Y, 1f);
        if (aspect > 1f) clipLen /= aspect;

        return clipLen > float.Epsilon ? gizmoSizeClipSpace / clipLen : 1f;
    }

    /// <summary>
    /// Ray–plane intersection. Plane is (normal.xyz, d) — point P is on plane when dot(P, normal)+d=0.
    /// Returns t ≥ 0 on hit, negative on miss/parallel.
    /// Equivalent to ImGuizmo's IntersectRayPlane.
    /// </summary>
    public static float IntersectRayPlane(Vector3 rayOrigin, Vector3 rayDir, Vector4 plane)
    {
        var normal = new Vector3(plane.X, plane.Y, plane.Z);
        float denom = Vector3.Dot(rayDir, normal);
        if (MathF.Abs(denom) < 1e-6f) return -1f;
        float num = -(Vector3.Dot(rayOrigin, normal) + plane.W);
        return num / denom;
    }

    /// <summary>
    /// Builds a plane through `point` with the given normal, in (nx,ny,nz,d) form.
    /// </summary>
    public static Vector4 BuildPlane(Vector3 point, Vector3 normal)
    {
        var n = Vector3.Normalize(normal);
        return new Vector4(n.X, n.Y, n.Z, -Vector3.Dot(n, point));
    }

    /// <summary>
    /// Returns the closest point on segment [a,b] to point p (all in screen/2D space).
    /// Equivalent to ImGuizmo's PointOnSegment.
    /// </summary>
    public static Vector2 PointOnSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len2 = Vector2.Dot(ab, ab);
        if (len2 < float.Epsilon) return a;
        float t = MathF.Max(0f, MathF.Min(1f, Vector2.Dot(p - a, ab) / len2));
        return a + ab * t;
    }

    /// <summary>
    /// Builds a ray from a viewport pixel position using the inverse view-projection.
    /// </summary>
    public static (Vector3 origin, Vector3 direction) BuildRay(
        Vector2 mousePos, Vector2 viewportPos, Vector2 viewportSize, Matrix viewProj)
    {
        float ndcX =  (mousePos.X - viewportPos.X) / viewportSize.X *  2f - 1f;
        float ndcY = -((mousePos.Y - viewportPos.Y) / viewportSize.Y * 2f - 1f);

        var invVP   = Matrix.Invert(viewProj);
        var nearClip = new Vector4(ndcX, ndcY, 0f, 1f);
        var farClip  = new Vector4(ndcX, ndcY, 1f, 1f);

        var nearW = Vector4.Transform(nearClip, invVP); nearW /= nearW.W;
        var farW  = Vector4.Transform(farClip,  invVP); farW  /= farW.W;

        var origin = new Vector3(nearW.X, nearW.Y, nearW.Z);
        var dir    = Vector3.Normalize(new Vector3(farW.X - nearW.X, farW.Y - nearW.Y, farW.Z - nearW.Z));
        return (origin, dir);
    }

    /// <summary>
    /// Packs a Vector4 (0–1 RGBA) into ImGui's packed uint color (ABGR byte order).
    /// </summary>
    public static uint PackColor(Vector4 c)
    {
        uint r = (uint)MathF.Round(c.X * 255f);
        uint g = (uint)MathF.Round(c.Y * 255f);
        uint b = (uint)MathF.Round(c.Z * 255f);
        uint a = (uint)MathF.Round(c.W * 255f);
        return (a << 24) | (b << 16) | (g << 8) | r;
    }

    /// <summary>Returns screen-space distance between two world points.</summary>
    public static float ScreenDistance(Vector3 a, Vector3 b, Matrix viewProj,
                                       Vector2 viewportPos, Vector2 viewportSize)
        => (WorldToScreen(a, viewProj, viewportPos, viewportSize) -
            WorldToScreen(b, viewProj, viewportPos, viewportSize)).Length();
}
```

- [ ] **Step 4: Run tests — confirm pass**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/ --filter "ImGuizmoMathTests"
```
Expected: All 5 pass.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoMath.cs \
        tests/Fluint.Implementation.Geometry.Tests/ImGuizmoMathTests.cs
git commit -m "feat: implement ImGuizmoMath with WorldToScreen, ray intersection, screen factor"
```

---

## Task 3: ImGuizmoHitTest

**Files:**
- Create: `src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoHitTest.cs`

Ports the per-handle proximity tests from `ImGuizmo.cpp`. The C++ code tests handles in priority order — translate arrows first, then plane handles, then rotate rings, then scale handles, then screen-space controls. We preserve that priority with early returns.

Pixel threshold constants match ImGuizmo defaults: axis segments = 12 px, rings = 8 px, plane quads tested by NDC UV coverage.

- [ ] **Step 1: Create ImGuizmoHitTest.cs**

```csharp
// src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoHitTest.cs
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Gizmos.ImGuizmo;

/// <summary>
/// Returns the GizmoHandle (if any) under the cursor.
/// All logic is ported from the per-operation hit-test sections of ImGuizmo.cpp.
/// </summary>
public static class ImGuizmoHitTest
{
    // Pixel thresholds (from ImGuizmo source)
    private const float AxisHitPx   = 12f;
    private const float RingHitPx   =  8f;
    private const float ScreenBoxPx = 10f;

    // UV extents for plane quad handles (from ImGuizmo quadUV constants)
    private const float PlaneMin = 0.5f;
    private const float PlaneMax = 0.8f;

    public static GizmoHandle Test(Vector2 mousePos, Vector3 gizmoOrigin, float screenFactor,
                                   Matrix viewProj, Vector2 viewportPos, Vector2 viewportSize,
                                   GizmoHandle activeOperation)
    {
        var (rayOrigin, rayDir) = ImGuizmoMath.BuildRay(mousePos, viewportPos, viewportSize, viewProj);

        var screenOrigin = ImGuizmoMath.WorldToScreen(gizmoOrigin, viewProj, viewportPos, viewportSize);

        // ── Translate axis arrows ──────────────────────────────────────────
        GizmoHandle axisHit = TestTranslateAxes(mousePos, gizmoOrigin, screenFactor,
                                                 viewProj, viewportPos, viewportSize);
        if (axisHit != GizmoHandle.None) return axisHit;

        // ── Translate plane handles ────────────────────────────────────────
        GizmoHandle planeHit = TestTranslatePlanes(rayOrigin, rayDir, gizmoOrigin, screenFactor,
                                                    viewProj, viewportPos, viewportSize);
        if (planeHit != GizmoHandle.None) return planeHit;

        // ── Screen-space translate (center square) ─────────────────────────
        if ((mousePos - screenOrigin).Length() < ScreenBoxPx)
            return GizmoHandle.TranslateScreen;

        // ── Rotate rings ──────────────────────────────────────────────────
        GizmoHandle rotHit = TestRotateRings(mousePos, rayOrigin, rayDir, gizmoOrigin, screenFactor,
                                              viewProj, viewportPos, viewportSize);
        if (rotHit != GizmoHandle.None) return rotHit;

        // ── Scale handles ─────────────────────────────────────────────────
        GizmoHandle scaleHit = TestScaleHandles(mousePos, gizmoOrigin, screenFactor,
                                                 viewProj, viewportPos, viewportSize);
        if (scaleHit != GizmoHandle.None) return scaleHit;

        // ── Outer rotate-screen ring ──────────────────────────────────────
        float dist = (mousePos - screenOrigin).Length();
        float outerRadius = screenFactor * 1.4f * 60f; // approximate pixel radius
        if (dist >= outerRadius - 4f && dist <= outerRadius + 4f)
            return GizmoHandle.RotateScreen;

        // ── Center scale-XYZ cube ─────────────────────────────────────────
        if ((mousePos - screenOrigin).Length() < ScreenBoxPx * 1.2f)
            return GizmoHandle.ScaleXYZ;

        return GizmoHandle.None;
    }

    // ── Translate axis arrows ────────────────────────────────────────────

    private static GizmoHandle TestTranslateAxes(Vector2 mousePos, Vector3 origin, float sf,
                                                   Matrix vp, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 axis, GizmoHandle handle)[] axes = {
            (Vector3.UnitX, GizmoHandle.TranslateX),
            (Vector3.UnitY, GizmoHandle.TranslateY),
            (Vector3.UnitZ, GizmoHandle.TranslateZ),
        };

        foreach (var (axis, handle) in axes)
        {
            var start  = ImGuizmoMath.WorldToScreen(origin + axis * sf * 0.1f, vp, vpPos, vpSize);
            var end    = ImGuizmoMath.WorldToScreen(origin + axis * sf,        vp, vpPos, vpSize);
            var closest = ImGuizmoMath.PointOnSegment(mousePos, start, end);
            if ((closest - mousePos).Length() < AxisHitPx) return handle;
        }
        return GizmoHandle.None;
    }

    // ── Translate plane quad handles ─────────────────────────────────────
    // A plane quad handle (e.g. XY) lives in the space of two axes.
    // It's hit when the ray intersects its plane and the hit point falls in [0.5,0.8] on both axes.

    private static GizmoHandle TestTranslatePlanes(Vector3 rayO, Vector3 rayD, Vector3 origin, float sf,
                                                    Matrix vp, Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 u, Vector3 v, Vector4 plane, GizmoHandle handle)[] quads = {
            (Vector3.UnitX, Vector3.UnitY, ImGuizmoMath.BuildPlane(origin, Vector3.UnitZ), GizmoHandle.TranslateXY),
            (Vector3.UnitX, Vector3.UnitZ, ImGuizmoMath.BuildPlane(origin, Vector3.UnitY), GizmoHandle.TranslateXZ),
            (Vector3.UnitY, Vector3.UnitZ, ImGuizmoMath.BuildPlane(origin, Vector3.UnitX), GizmoHandle.TranslateYZ),
        };

        foreach (var (u, v2, plane, handle) in quads)
        {
            float t = ImGuizmoMath.IntersectRayPlane(rayO, rayD, plane);
            if (t < 0f) continue;
            var hit  = rayO + rayD * t;
            var diff = hit  - origin;
            float du = Vector3.Dot(diff, u) / sf;
            float dv = Vector3.Dot(diff, v2) / sf;
            if (du >= PlaneMin && du <= PlaneMax && dv >= PlaneMin && dv <= PlaneMax)
                return handle;
        }
        return GizmoHandle.None;
    }

    // ── Rotate rings ─────────────────────────────────────────────────────
    // For each ring, intersect the ray with the axis plane, find the point on the circle
    // closest to that intersection, then test screen-space distance.

    private static GizmoHandle TestRotateRings(Vector2 mousePos, Vector3 rayO, Vector3 rayD,
                                                Vector3 origin, float sf, Matrix vp,
                                                Vector2 vpPos, Vector2 vpSize)
    {
        (Vector3 normal, GizmoHandle handle)[] rings = {
            (Vector3.UnitX, GizmoHandle.RotateX),
            (Vector3.UnitY, GizmoHandle.RotateY),
            (Vector3.UnitZ, GizmoHandle.RotateZ),
        };
        float ringRadius = sf * 1.2f;

        foreach (var (normal, handle) in rings)
        {
            var plane = ImGuizmoMath.BuildPlane(origin, normal);
            float t   = ImGuizmoMath.IntersectRayPlane(rayO, rayD, plane);
            if (t < 0f) continue;

            var  hit      = rayO + rayD * t;
            var  localHit = hit - origin;
            // Project onto ring radius
            var  onRing   = localHit;
            // Remove the normal component so we get a point in the ring's plane
            onRing -= normal * Vector3.Dot(localHit, normal);
            if (onRing.LengthSquared() < float.Epsilon) continue;
            var  ringPoint = origin + Vector3.Normalize(onRing) * ringRadius;

            var  screenRing  = ImGuizmoMath.WorldToScreen(ringPoint, vp, vpPos, vpSize);
            if ((mousePos - screenRing).Length() < RingHitPx) return handle;
        }
        return GizmoHandle.None;
    }

    // ── Scale handles (cube tips at axis ends) ────────────────────────────

    private static GizmoHandle TestScaleHandles(Vector2 mousePos, Vector3 origin, float sf,
                                                  Matrix vp, Vector2 vpPos, Vector2 vpSize)
    {
        float startOff = 1.0f;
        float tipSize  = 0.12f;
        (Vector3 axis, GizmoHandle handle)[] axes = {
            (Vector3.UnitX, GizmoHandle.ScaleX),
            (Vector3.UnitY, GizmoHandle.ScaleY),
            (Vector3.UnitZ, GizmoHandle.ScaleZ),
        };

        foreach (var (axis, handle) in axes)
        {
            var tipCenter  = ImGuizmoMath.WorldToScreen(origin + axis * sf * startOff, vp, vpPos, vpSize);
            if ((mousePos - tipCenter).Length() < AxisHitPx) return handle;
        }
        return GizmoHandle.None;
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
git add src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoHitTest.cs
git commit -m "feat: implement ImGuizmoHitTest for all handle types"
```

---

## Task 4: ImGuizmoRenderer — style colors + translate handles

**Files:**
- Create: `src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoRenderer.cs`

Colors match ImGuizmo's `Style` defaults. All `ImDrawList` calls use `System.Numerics.Vector2` (ImGui.NET's type); we convert from `Fluint.Layer.Mathematics.Vector2` via a static helper.

- [ ] **Step 1: Create ImGuizmoRenderer.cs with colors + translate**

```csharp
// src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoRenderer.cs
using System;
using System.Numerics; // ImGui.NET uses System.Numerics types
using Fluint.Layer.Mathematics;
using ImGuiNET;

namespace Fluint.Editor.Base.Gizmos.ImGuizmo;

/// <summary>
/// Draws translate/rotate/scale gizmo handles to an ImDrawListPtr.
/// All colors and sizes are ported from ImGuizmo's Style defaults.
/// </summary>
public static class ImGuizmoRenderer
{
    // ── Colors — ported from ImGuizmo Style constructor defaults ──────────
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorX      = new(0.666f, 0.000f, 0.000f, 1.000f);
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorY      = new(0.000f, 0.666f, 0.000f, 1.000f);
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorZ      = new(0.000f, 0.000f, 0.666f, 1.000f);
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorPlaneX = new(0.666f, 0.000f, 0.000f, 0.380f);
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorPlaneY = new(0.000f, 0.666f, 0.000f, 0.380f);
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorPlaneZ = new(0.000f, 0.000f, 0.666f, 0.380f);
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorHover  = new(1.000f, 1.000f, 1.000f, 1.000f);
    private static readonly Fluint.Layer.Mathematics.Vector4 ColorActive = new(1.000f, 0.850f, 0.000f, 1.000f);

    // Number of segments for circles/arcs
    private const int CircleSegments = 64;

    // ── Translate ─────────────────────────────────────────────────────────

    public static void DrawTranslate(ImDrawListPtr dl, Fluint.Layer.Mathematics.Vector3 origin,
                                     float screenFactor, GizmoHandle hovered, GizmoHandle active,
                                     Fluint.Layer.Mathematics.Matrix viewProj,
                                     Fluint.Layer.Mathematics.Vector2 vpPos,
                                     Fluint.Layer.Mathematics.Vector2 vpSize)
    {
        (Fluint.Layer.Mathematics.Vector3 axis, Fluint.Layer.Mathematics.Vector4 color,
         GizmoHandle handle, GizmoHandle planeHandle,
         Fluint.Layer.Mathematics.Vector4 planeColor)[] entries = {
            (Fluint.Layer.Mathematics.Vector3.UnitX, ColorX, GizmoHandle.TranslateX,
             GizmoHandle.TranslateXY, ColorPlaneZ),
            (Fluint.Layer.Mathematics.Vector3.UnitY, ColorY, GizmoHandle.TranslateY,
             GizmoHandle.TranslateYZ, ColorPlaneX),
            (Fluint.Layer.Mathematics.Vector3.UnitZ, ColorZ, GizmoHandle.TranslateZ,
             GizmoHandle.TranslateXZ, ColorPlaneY),
        };

        foreach (var (axis, color, handle, _, _) in entries)
        {
            var col  = PickColor(color, handle, hovered, active);
            var from = ImGuizmoMath.WorldToScreen(origin,                      viewProj, vpPos, vpSize);
            var to   = ImGuizmoMath.WorldToScreen(origin + axis * screenFactor, viewProj, vpPos, vpSize);
            dl.AddLine(ToVec2(from), ToVec2(to), ImGuizmoMath.PackColor(col), 2f);
            DrawArrowHead(dl, from, to, col, 6f);
        }

        // Plane quad handles
        (Fluint.Layer.Mathematics.Vector3 u, Fluint.Layer.Mathematics.Vector3 v2,
         Fluint.Layer.Mathematics.Vector4 fill, GizmoHandle planeHandle)[] planes = {
            (Fluint.Layer.Mathematics.Vector3.UnitX, Fluint.Layer.Mathematics.Vector3.UnitY,
             ColorPlaneZ, GizmoHandle.TranslateXY),
            (Fluint.Layer.Mathematics.Vector3.UnitX, Fluint.Layer.Mathematics.Vector3.UnitZ,
             ColorPlaneY, GizmoHandle.TranslateXZ),
            (Fluint.Layer.Mathematics.Vector3.UnitY, Fluint.Layer.Mathematics.Vector3.UnitZ,
             ColorPlaneX, GizmoHandle.TranslateYZ),
        };

        foreach (var (u, v2, fill, planeHandle) in planes)
        {
            var col = PickColor(fill, planeHandle, hovered, active);
            float lo = 0.5f * screenFactor;
            float hi = 0.8f * screenFactor;
            var p0 = ToVec2(ImGuizmoMath.WorldToScreen(origin + u * lo + v2 * lo, viewProj, vpPos, vpSize));
            var p1 = ToVec2(ImGuizmoMath.WorldToScreen(origin + u * hi + v2 * lo, viewProj, vpPos, vpSize));
            var p2 = ToVec2(ImGuizmoMath.WorldToScreen(origin + u * hi + v2 * hi, viewProj, vpPos, vpSize));
            var p3 = ToVec2(ImGuizmoMath.WorldToScreen(origin + u * lo + v2 * hi, viewProj, vpPos, vpSize));
            dl.AddQuadFilled(p0, p1, p2, p3, ImGuizmoMath.PackColor(col));
        }
    }

    // ── Rotate ────────────────────────────────────────────────────────────

    public static void DrawRotate(ImDrawListPtr dl, Fluint.Layer.Mathematics.Vector3 origin,
                                  float screenFactor, GizmoHandle hovered, GizmoHandle active,
                                  Fluint.Layer.Mathematics.Matrix viewProj,
                                  Fluint.Layer.Mathematics.Vector2 vpPos,
                                  Fluint.Layer.Mathematics.Vector2 vpSize)
    {
        (Fluint.Layer.Mathematics.Vector3 axis, Fluint.Layer.Mathematics.Vector3 tangent,
         Fluint.Layer.Mathematics.Vector4 color, GizmoHandle handle)[] rings = {
            (Fluint.Layer.Mathematics.Vector3.UnitX, Fluint.Layer.Mathematics.Vector3.UnitY,
             ColorX, GizmoHandle.RotateX),
            (Fluint.Layer.Mathematics.Vector3.UnitY, Fluint.Layer.Mathematics.Vector3.UnitZ,
             ColorY, GizmoHandle.RotateY),
            (Fluint.Layer.Mathematics.Vector3.UnitZ, Fluint.Layer.Mathematics.Vector3.UnitX,
             ColorZ, GizmoHandle.RotateZ),
        };

        float ringRadius = screenFactor * 1.2f;

        foreach (var (axis, tangent, color, handle) in rings)
        {
            var col   = PickColor(color, handle, hovered, active);
            var bitangent = Fluint.Layer.Mathematics.Vector3.Cross(axis, tangent);

            DrawCircle(dl, origin, axis, tangent, bitangent, ringRadius, viewProj, vpPos, vpSize,
                       ImGuizmoMath.PackColor(col), 2f);
        }

        // Outer screen-space circle
        var screenC = ToVec2(ImGuizmoMath.WorldToScreen(origin, viewProj, vpPos, vpSize));
        float outerR = screenFactor * 1.4f * 60f;
        var outerCol = PickColor(new Fluint.Layer.Mathematics.Vector4(0.8f, 0.8f, 0.8f, 0.6f),
                                 GizmoHandle.RotateScreen, hovered, active);
        dl.AddCircle(screenC, outerR, ImGuizmoMath.PackColor(outerCol), CircleSegments, 1.5f);
    }

    // ── Scale ─────────────────────────────────────────────────────────────

    public static void DrawScale(ImDrawListPtr dl, Fluint.Layer.Mathematics.Vector3 origin,
                                 float screenFactor, GizmoHandle hovered, GizmoHandle active,
                                 Fluint.Layer.Mathematics.Matrix viewProj,
                                 Fluint.Layer.Mathematics.Vector2 vpPos,
                                 Fluint.Layer.Mathematics.Vector2 vpSize)
    {
        (Fluint.Layer.Mathematics.Vector3 axis, Fluint.Layer.Mathematics.Vector4 color,
         GizmoHandle handle)[] entries = {
            (Fluint.Layer.Mathematics.Vector3.UnitX, ColorX, GizmoHandle.ScaleX),
            (Fluint.Layer.Mathematics.Vector3.UnitY, ColorY, GizmoHandle.ScaleY),
            (Fluint.Layer.Mathematics.Vector3.UnitZ, ColorZ, GizmoHandle.ScaleZ),
        };

        foreach (var (axis, color, handle) in entries)
        {
            var col   = PickColor(color, handle, hovered, active);
            var from  = ImGuizmoMath.WorldToScreen(origin,                      viewProj, vpPos, vpSize);
            var to    = ImGuizmoMath.WorldToScreen(origin + axis * screenFactor, viewProj, vpPos, vpSize);
            dl.AddLine(ToVec2(from), ToVec2(to), ImGuizmoMath.PackColor(col), 2f);
            DrawScaleCube(dl, to, 5f, ImGuizmoMath.PackColor(col));
        }

        // Center cube (uniform scale)
        var center = ToVec2(ImGuizmoMath.WorldToScreen(origin, viewProj, vpPos, vpSize));
        var centerCol = PickColor(new Fluint.Layer.Mathematics.Vector4(0.9f, 0.9f, 0.9f, 1f),
                                  GizmoHandle.ScaleXYZ, hovered, active);
        dl.AddRectFilled(center - new Vector2(5, 5), center + new Vector2(5, 5),
                         ImGuizmoMath.PackColor(centerCol));
    }

    // ── Private helpers ───────────────────────────────────────────────────

    private static Fluint.Layer.Mathematics.Vector4 PickColor(
        Fluint.Layer.Mathematics.Vector4 def, GizmoHandle handle,
        GizmoHandle hovered, GizmoHandle active)
    {
        if (active  == handle) return ColorActive;
        if (hovered == handle) return ColorHover;
        return def;
    }

    private static void DrawArrowHead(ImDrawListPtr dl,
                                      Fluint.Layer.Mathematics.Vector2 from,
                                      Fluint.Layer.Mathematics.Vector2 to,
                                      Fluint.Layer.Mathematics.Vector4 col, float size)
    {
        var dir  = to - from;
        float len = dir.Length();
        if (len < float.Epsilon) return;
        dir /= len;
        var perp = new Fluint.Layer.Mathematics.Vector2(-dir.Y, dir.X) * size;
        var tip  = ToVec2(to);
        var b1   = ToVec2(to - dir * (size * 2) + perp);
        var b2   = ToVec2(to - dir * (size * 2) - perp);
        dl.AddTriangleFilled(tip, b1, b2, ImGuizmoMath.PackColor(col));
    }

    private static void DrawCircle(ImDrawListPtr dl,
                                   Fluint.Layer.Mathematics.Vector3 center,
                                   Fluint.Layer.Mathematics.Vector3 axis,
                                   Fluint.Layer.Mathematics.Vector3 tangent,
                                   Fluint.Layer.Mathematics.Vector3 bitangent,
                                   float radius,
                                   Fluint.Layer.Mathematics.Matrix viewProj,
                                   Fluint.Layer.Mathematics.Vector2 vpPos,
                                   Fluint.Layer.Mathematics.Vector2 vpSize,
                                   uint color, float thickness)
    {
        int segs = CircleSegments;
        var prev = Vector2.Zero;
        for (int i = 0; i <= segs; i++)
        {
            float a = i * MathF.PI * 2f / segs;
            var wp = center + (tangent * MathF.Cos(a) + bitangent * MathF.Sin(a)) * radius;
            var sp = ToVec2(ImGuizmoMath.WorldToScreen(wp, viewProj, vpPos, vpSize));
            if (i > 0) dl.AddLine(prev, sp, color, thickness);
            prev = sp;
        }
    }

    private static void DrawScaleCube(ImDrawListPtr dl, Fluint.Layer.Mathematics.Vector2 center,
                                      float half, uint color)
    {
        var c = ToVec2(center);
        dl.AddRectFilled(c - new Vector2(half, half), c + new Vector2(half, half), color);
    }

    private static Vector2 ToVec2(Fluint.Layer.Mathematics.Vector2 v)
        => new(v.X, v.Y);
}
```

- [ ] **Step 2: Build**

```
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Editor.Base/Gizmos/ImGuizmo/ImGuizmoRenderer.cs
git commit -m "feat: implement ImGuizmoRenderer for translate, rotate, and scale handles"
```

---

## Task 5: TransformGizmo — orchestration

**Files:**
- Create: `src/Fluint.Editor.Base/Gizmos/TransformGizmo.cs`

`TransformGizmo` is instantiated by `ViewportRenderer` and called each ImGui frame. It manages:
- Current hovered handle (updated every frame from `ImGuizmoHitTest.Test`)
- Current active handle (set on mouse-down, cleared on mouse-up)
- A `TransformSession?` created when the mouse goes down on a handle

- [ ] **Step 1: Create TransformGizmo.cs**

```csharp
// src/Fluint.Editor.Base/Gizmos/TransformGizmo.cs
using Fluint.Editor.Base.Gizmos.ImGuizmo;
using Fluint.Editor.Base.Transform;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Mathematics;
using ImGuiNET;

namespace Fluint.Editor.Base.Gizmos;

public sealed class TransformGizmo
{
    private readonly IGeometrySystem _system;
    private readonly IUndoStack      _undoStack;

    private GizmoHandle     _hovered = GizmoHandle.None;
    private GizmoHandle     _active  = GizmoHandle.None;
    private TransformSession _session;

    public TransformGizmo(IGeometrySystem system, IUndoStack undoStack)
    {
        _system    = system;
        _undoStack = undoStack;
    }

    /// <summary>
    /// Call once per ImGui frame, inside the viewport Begin/End block.
    /// mousePos, mouseDelta: in viewport pixel coordinates.
    /// mouseDown: true on the first frame the LMB is down.
    /// mouseReleased: true on the frame LMB is released.
    /// viewProj: view * projection matrix.
    /// vpPos, vpSize: viewport pixel origin and dimensions.
    /// </summary>
    public void Tick(Vector2 mousePos, Vector2 mouseDelta, bool mouseDown, bool mouseReleased,
                     Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        var centroid = ComputeCentroid();
        if (centroid == null) return;
        var c = centroid.Value;

        var screenFactor = ImGuizmoMath.ComputeScreenFactor(c, viewProj, vpSize);

        // Hit-test every frame
        _hovered = ImGuizmoHitTest.Test(mousePos, c, screenFactor, viewProj, vpPos, vpSize, _active);

        // Start a new session on mouse-down over a handle
        if (mouseDown && _session == null && _hovered != GizmoHandle.None)
        {
            _active  = _hovered;
            _session = new TransformSession(
                HandleToTransformType(_hovered),
                HandleToAxisConstraint(_hovered),
                _system, _undoStack);
        }

        // Update and confirm/cancel the active session
        if (_session != null)
        {
            _session.Update(mouseDelta, viewProj, vpSize, mousePos);

            if (mouseReleased)
            {
                _session.Confirm();
                _session = null;
                _active  = GizmoHandle.None;
            }
        }

        // Draw the appropriate gizmo for the current operation
        var dl = ImGui.GetWindowDrawList();
        ImGuizmoRenderer.DrawTranslate(dl, c, screenFactor, _hovered, _active, viewProj, vpPos, vpSize);
    }

    private Vector3? ComputeCentroid()
    {
        var sum   = Vector3.Zero;
        int count = 0;

        foreach (var mesh in _system.Meshes)
        {
            if (mesh.Selected)
            {
                foreach (var v in mesh.Vertices) { sum += v.Position; count++; }
            }
            else if (_system.ActiveMesh == mesh)
            {
                foreach (var v in mesh.Vertices)
                    if (v.Selected) { sum += v.Position; count++; }
            }
        }

        return count > 0 ? sum / count : null;
    }

    private static TransformType HandleToTransformType(GizmoHandle h)
    {
        if (h >= GizmoHandle.RotateX && h <= GizmoHandle.RotateScreen) return TransformType.Rotate;
        if (h >= GizmoHandle.ScaleX  && h <= GizmoHandle.ScaleXYZ)     return TransformType.Scale;
        return TransformType.Translate;
    }

    private static AxisConstraint HandleToAxisConstraint(GizmoHandle h) => h switch
    {
        GizmoHandle.TranslateX or GizmoHandle.ScaleX or GizmoHandle.RotateX => AxisConstraint.X,
        GizmoHandle.TranslateY or GizmoHandle.ScaleY or GizmoHandle.RotateY => AxisConstraint.Y,
        GizmoHandle.TranslateZ or GizmoHandle.ScaleZ or GizmoHandle.RotateZ => AxisConstraint.Z,
        _ => AxisConstraint.Free
    };
}
```

- [ ] **Step 2: Build**

```
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: Build succeeded.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Editor.Base/Gizmos/TransformGizmo.cs
git commit -m "feat: implement TransformGizmo orchestrating hit-test, session, and rendering"
```

---

## Task 6: ViewCubeRenderer

**Files:**
- Create: `src/Fluint.Editor.Base/Gizmos/ViewCubeRenderer.cs`

Draws a small orientation cube in the top-right viewport corner using ImGui's `ImDrawListPtr`. Clicking a face snaps the camera to that axis. Inspired by ImGuizmo's `ViewManipulate`.

- [ ] **Step 1: Create ViewCubeRenderer.cs**

```csharp
// src/Fluint.Editor.Base/Gizmos/ViewCubeRenderer.cs
using System;
using System.Numerics;
using Fluint.Layer.Graphics;
using Fluint.Layer.Mathematics;
using ImGuiNET;

namespace Fluint.Editor.Base.Gizmos;

public sealed class ViewCubeRenderer
{
    private const float CubeSize  = 80f;
    private const float Padding   = 10f;

    private static readonly (Fluint.Layer.Mathematics.Vector3 normal,
                              string label, uint color)[] Faces = {
        ( Fluint.Layer.Mathematics.Vector3.UnitX,    "X+", 0xFF4444CC),
        (-Fluint.Layer.Mathematics.Vector3.UnitX,    "X-", 0xFF334499),
        ( Fluint.Layer.Mathematics.Vector3.UnitY,    "Y+", 0xFF44CC44),
        (-Fluint.Layer.Mathematics.Vector3.UnitY,    "Y-", 0xFF339933),
        ( Fluint.Layer.Mathematics.Vector3.UnitZ,    "Z+", 0xFFCC4444),
        (-Fluint.Layer.Mathematics.Vector3.UnitZ,    "Z-", 0xFF994433),
    };

    private readonly ICamera _camera;

    public ViewCubeRenderer(ICamera camera)
    {
        _camera = camera;
    }

    /// <summary>
    /// Call inside the viewport ImGui Begin/End block.
    /// mousePos: viewport-local pixel position.
    /// mouseClicked: true on the frame LMB was pressed.
    /// vpPos, vpSize: viewport pixel position and dimensions.
    /// </summary>
    public void Tick(Vector2 mousePos, bool mouseClicked, Vector2 vpPos, Vector2 vpSize)
    {
        var dl = ImGui.GetWindowDrawList();

        // Top-right corner
        var origin = new Vector2(
            vpPos.X + vpSize.X - CubeSize - Padding,
            vpPos.Y + Padding
        );

        var viewProj = _camera.GetViewMatrix() * _camera.GetProjectionMatrix();
        var fl       = new Fluint.Layer.Mathematics.Vector2(vpPos.X, vpPos.Y);
        var fs       = new Fluint.Layer.Mathematics.Vector2(vpSize.X, vpSize.Y);
        var cubeOrigin = Fluint.Layer.Mathematics.Vector3.Zero; // view cube is centered at origin in view space

        // Draw a simple projected cube outline for each visible face
        DrawCubeBackground(dl, origin);

        foreach (var (normal, label, color) in Faces)
        {
            var faceCenter = DrawFace(dl, normal, label, color, origin, viewProj, fl, fs);
            if (mouseClicked && faceCenter.HasValue &&
                IsMouseInFaceRect(mousePos, faceCenter.Value, CubeSize * 0.25f))
            {
                SnapCameraToAxis(normal);
            }
        }
    }

    private static void DrawCubeBackground(ImDrawListPtr dl, Vector2 origin)
    {
        dl.AddRectFilled(origin, origin + new Vector2(CubeSize, CubeSize), 0x88000000, 4f);
        dl.AddRect(origin, origin + new Vector2(CubeSize, CubeSize), 0xFF888888, 4f);
    }

    private static Vector2? DrawFace(ImDrawListPtr dl,
                                     Fluint.Layer.Mathematics.Vector3 normal, string label,
                                     uint color, Vector2 cubeOrigin,
                                     Fluint.Layer.Mathematics.Matrix viewProj,
                                     Fluint.Layer.Mathematics.Vector2 vpPos,
                                     Fluint.Layer.Mathematics.Vector2 vpSize)
    {
        // Project the face normal center to screen within the cube minimap
        var clip = Fluint.Layer.Mathematics.Vector4.Transform(
            new Fluint.Layer.Mathematics.Vector4(normal * 0.5f, 1f), viewProj);
        if (clip.W <= 0f) return null; // behind camera
        var ndc = new Fluint.Layer.Mathematics.Vector2(clip.X / clip.W, clip.Y / clip.W);

        // Map NDC to cube minimap pixel space
        var localPos = new Vector2(
            (ndc.X * 0.5f + 0.5f) * CubeSize,
            (1f - (ndc.Y * 0.5f + 0.5f)) * CubeSize
        );
        var screenPos = cubeOrigin + localPos;
        float r       = CubeSize * 0.2f;

        // Only draw faces that are on the camera-facing side (positive z in clip)
        if (clip.Z / clip.W < 0f) return null;

        dl.AddCircleFilled(screenPos, r, color);
        dl.AddText(screenPos - new Vector2(6, 6), 0xFFFFFFFF, label);
        return screenPos;
    }

    private static bool IsMouseInFaceRect(Vector2 mouse, Vector2 faceCenter, float radius)
        => (mouse - faceCenter).LengthSquared() < radius * radius;

    private void SnapCameraToAxis(Fluint.Layer.Mathematics.Vector3 normal)
    {
        float dist = (_camera.Position - Fluint.Layer.Mathematics.Vector3.Zero).Length();
        if (dist < 0.01f) dist = 5f;
        _camera.Position = normal * dist;
        _camera.Yaw      = MathF.Atan2(-normal.Z, -normal.X) * 180f / MathF.PI + 180f;
        _camera.Pitch    = MathF.Asin(normal.Y) * 180f / MathF.PI * -1f;
        _camera.UpdateVectors();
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
git add src/Fluint.Editor.Base/Gizmos/ViewCubeRenderer.cs
git commit -m "feat: implement ViewCubeRenderer with face-click camera snap"
```

---

## Task 7: Wire TransformGizmo + ViewCubeRenderer into ViewportRenderer

**Files:**
- Modify: `src/Fluint.Editor.Base/ViewportRenderer.cs`

Both `TransformGizmo` and `ViewCubeRenderer` must run inside the viewport's `ImGui.Begin`/`ImGui.End` block, after the 3D scene submission, so their draw calls land in the correct ImGui window draw list.

- [ ] **Step 1: Add fields and construction**

In `ViewportRenderer.cs`, add fields:

```csharp
private TransformGizmo   _transformGizmo;
private ViewCubeRenderer _viewCubeRenderer;
```

In the constructor (after `IGeometrySystem` and `IUndoStack` are available from the packet):

```csharp
_transformGizmo   = new TransformGizmo(
    _packet.GetSingleton<IGeometrySystem>(),
    _packet.GetSingleton<IUndoStack>());
_viewCubeRenderer = new ViewCubeRenderer(/* camera set in Start() or wired here */);
```

If `ICamera` isn't available at construction time, assign it in `Start()` once the context is initialised.

- [ ] **Step 2: Call Tick in the ImGui render pass**

Inside `ViewportRenderer.Render()`, after `ImGui.Begin(...)` for the viewport window and after the 3D pipeline submit, add:

```csharp
var dl       = ImGui.GetWindowDrawList();
var vpPos    = ImGui.GetWindowPos();
var vpSize   = ImGui.GetContentRegionAvail();
var vpPosF   = new Fluint.Layer.Mathematics.Vector2(vpPos.X, vpPos.Y);
var vpSizeF  = new Fluint.Layer.Mathematics.Vector2(vpSize.X, vpSize.Y);
var view     = Camera.GetViewMatrix();
var proj     = Camera.GetProjectionMatrix();
var viewProj = view * proj;

var io           = ImGui.GetIO();
var mousePos     = new Fluint.Layer.Mathematics.Vector2(io.MousePos.X, io.MousePos.Y);
var mouseDelta   = new Fluint.Layer.Mathematics.Vector2(io.MouseDelta.X, io.MouseDelta.Y);
bool mouseDown   = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
bool mouseUp     = ImGui.IsMouseReleased(ImGuiMouseButton.Left);

_transformGizmo.Tick(mousePos, mouseDelta, mouseDown, mouseUp, viewProj, vpPosF, vpSizeF);
_viewCubeRenderer.Tick(
    new System.Numerics.Vector2(mousePos.X, mousePos.Y),
    mouseDown,
    new System.Numerics.Vector2(vpPos.X, vpPos.Y),
    new System.Numerics.Vector2(vpSize.X, vpSize.Y));
```

- [ ] **Step 3: Build full solution**

```
dotnet build Fluint.sln
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 4: Run all tests**

```
dotnet test tests/Fluint.Implementation.Geometry.Tests/
```
Expected: All tests pass.

- [ ] **Step 5: Commit**

```bash
git add src/Fluint.Editor.Base/ViewportRenderer.cs
git commit -m "feat: wire TransformGizmo and ViewCubeRenderer into ImGui viewport pass"
```

---

## Task 8: End-to-end smoke verification

After all tasks are complete, verify the gizmo is live in the editor.

- [ ] **Step 1: Build and launch the editor**

```
dotnet run --project src/Fluint.Editor/Fluint.Editor.csproj
```
(Adjust project path to the editor entrypoint if it differs.)

- [ ] **Step 2: Confirm gizmo renders**

Open a viewport. Verify:
- Translate arrows appear at the selected object's centroid
- Arrows are red/green/blue (X/Y/Z)
- Hovering an arrow highlights it white
- View cube appears in the top-right corner

- [ ] **Step 3: Confirm drag-to-translate works**

Select a mesh (via SelectTool from SP1), drag the X arrow. Confirm:
- Mesh moves along X only
- `TransformHUD` shows `[TRANSLATE]  X`
- Releasing LMB confirms the transform
- `Ctrl+Z` undoes the move

- [ ] **Step 4: Tag SP3 complete**

```bash
git tag sp3-complete
```
