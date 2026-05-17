x2# Black Hole Ray Tracer — Design Spec
_Date: 2026-05-17_

## Overview

Add a physically-based black hole to the Fluint ray tracer. Rays bend through Schwarzschild geodesic integration (RK4), producing a correct photon sphere shadow, gravitational lensing ring, and a Doppler-shifted thin accretion disk. The black hole is an ECS entity editable in the Fluint editor, implemented as an `IHittable` that integrates cleanly with existing scenes.

---

## Architecture

### New Files

| File | Project | Purpose |
|------|---------|---------|
| `experimental/Fluint.Graphics.RayTracer/Physics/Schwarzschild.cs` | RayTracer | RK4 geodesic integrator |
| `experimental/Fluint.Graphics.RayTracer/Objects/BlackHole.cs` | RayTracer | `IHittable` implementation |
| `src/Fluint.Graphics.Base/Components/BlackHoleComponent.cs` | Graphics.Base | ECS component with parameters |
| `src/Fluint.Editor.Base/UI/BlackHoleInspector.cs` | Editor.Base | ImGui inspector panel |
| `src/Fluint.Layer/UI/IFloatSlider.cs` | Layer | New UI interface |
| `src/Fluint.UI.Base/FloatSlider.cs` | UI.Base | `IFloatSlider` ImGui implementation |
| `src/Fluint.Layer/UI/IFloatInput.cs` | Layer | New UI interface |
| `src/Fluint.UI.Base/FloatInput.cs` | UI.Base | `IFloatInput` ImGui implementation |

### Modified Files

| File | Change |
|------|--------|
| `experimental/Fluint.Graphics.RayTracer/Scenes/GeometryMeshWorld.cs` | Query ECS for `BlackHoleComponent`, build and register `BlackHole` IHittables in `Rebuild()` |

---

## Physics Core — `Schwarzschild.cs`

Integrates the Schwarzschild metric in isotropic Cartesian coordinates using 4th-order Runge-Kutta. State vector: `(Vector3 position, Vector3 direction)`.

**Acceleration at each step:**
```
a = -1.5 * rs² * (r⃗ / r^5)
```
where `rs` is the Schwarzschild radius and `r` is the scalar distance from the singularity.

**Integration terminates when:**
- `r < rs / 2` → event horizon absorbed
- `r > influenceRadius` → ray escaped, return bent exit direction
- ray crosses equatorial plane within disk annulus → accretion disk hit

**Step size:** Adaptive — `stepSize = baseStep * (r / rs)`, clamped to `[minStep, maxStep]`. Hard cap of 1000 steps.

**Public API:**
```csharp
public enum GeodesicResult { Absorbed, Escaped, DiskHit }

public GeodesicResult Integrate(
    Vector3 origin, Vector3 direction,
    float rs, float influenceRadius,
    float diskInner, float diskOuter,
    out Vector3 exitDirection,
    out Vector3 diskHitPoint);
```

---

## IHittable — `BlackHole.cs`

```csharp
public class BlackHole : IHittable
{
    private readonly BlackHoleComponent _params;
    private readonly HittableList _scene;
    private readonly Schwarzschild _integrator;
}
```

**`Hit()` logic:**

1. Early-out: if ray origin is further than `InfluenceRadius` from center and ray won't approach closer, return false.
2. Call `Schwarzschild.Integrate()`.
3. On `Absorbed`: return `HitRecord` with black emissive material (zero emission).
4. On `DiskHit`: compute Doppler factor, return `HitRecord` with procedural emissive color.
5. On `Escaped`: temporarily remove self from `_scene.Objects`, call `_scene.Hit()` with bent ray, re-add self, return that result.

**`BoundingBox()`:** Returns AABB of sphere with radius `InfluenceRadius`.

---

## Accretion Disk Shading

Disk is a flat annulus in the black hole's local y=0 plane, between `DiskInnerRadius` and `DiskOuterRadius`.

**Doppler shift:**
```
v = DiskAngularVelocity * hitRadius          (clamped: v < c)
D = sqrt((1 - v/c) / (1 + v/c))
```
Approaching side (negative x in local space): `v` is positive → blueshift.  
Receding side: `v` is negative → redshift.

**Color:** 3-point blackbody gradient evaluated at `T_base * D`:
- Hot (blueshift): blue-white
- Mid: orange-yellow
- Cool (redshift): deep red

**Intensity:** `DiskBrightness * D^4` (relativistic beaming).

No textures — fully procedural from radius and azimuth angle.

---

## ECS Component — `BlackHoleComponent.cs`

```csharp
public class BlackHoleComponent : IComponent
{
    public IEntity Entity { get; set; }

    public float SchwarzschildRadius { get; set; } = 1.0f;
    public float DiskInnerRadius     { get; set; } = 2.0f;
    public float DiskOuterRadius     { get; set; } = 6.0f;
    public float DiskBrightness      { get; set; } = 3.0f;
    public float DiskAngularVelocity { get; set; } = 0.3f;  // fraction of c at disk midpoint
    public float InfluenceRadius     { get; set; } = 20.0f; // auto-set to 20 * rs if not overridden
}
```

---

## Editor Panel — `BlackHoleInspector.cs`

`IGuiComponent` using only `IFloatSlider` and `ITextLabel` from `Fluint.UI.Base`. No direct ImGui calls in this file.

Five sliders:
| Property | Range | Label |
|----------|-------|-------|
| SchwarzschildRadius | 0.1 – 10 | "Schwarzschild Radius" |
| DiskInnerRadius | 0.5 – 20 | "Disk Inner Radius" |
| DiskOuterRadius | 1 – 40 | "Disk Outer Radius" |
| DiskBrightness | 0 – 20 | "Disk Brightness" |
| DiskAngularVelocity | 0 – 0.95 | "Angular Velocity (c)" |

On any `OnChanged`: call `scene.Rebuild()` so the ray tracer reconstructs the `BlackHole` IHittable with new parameters.

---

## New UI Widgets — `IFloatSlider` / `IFloatInput`

Added to `Fluint.Layer/UI/` and implemented in `Fluint.UI.Base/`:

```csharp
public interface IFloatSlider : IGuiComponent
{
    string Label { get; set; }
    float Value { get; set; }
    float Min { get; set; }
    float Max { get; set; }
    Action<float> OnChanged { get; set; }
}

public interface IFloatInput : IGuiComponent
{
    string Label { get; set; }
    float Value { get; set; }
    float Step { get; set; }
    Action<float> OnChanged { get; set; }
}
```

`FloatSlider` wraps `ImGui.SliderFloat()`. `FloatInput` wraps `ImGui.InputFloat()`. Both follow the existing `Button`/`TextBox` pattern: properties set before `Tick()`, `Tick()` renders.

---

## Scene Integration

`GeometryMeshWorld.Rebuild()` gains a new pass after geometry rebuild:

1. Query ECS for all entities with both `BlackHoleComponent` and `ITransform`.
2. For each: construct a `BlackHole` with the component's parameters and a reference to `this` (the HittableList).
3. Add to `Objects`.

The black hole position comes from the entity's `ITransform`. The disk normal is the entity's transform up-vector (i.e. rotating the entity tilts the disk). The geodesic integrator transforms rays into the black hole's local space before integration and transforms results back to world space.

---

## Non-Goals

- Kerr metric (rotating black holes) — Schwarzschild is sufficient for the iconic visual
- Real-time performance — this is the offline path tracer, render time increase per-ray is acceptable
- Multiple simultaneous black holes — single black hole per scene for now (the self-removal trick gets complicated with multiples)
