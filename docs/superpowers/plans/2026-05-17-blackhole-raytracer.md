# Black Hole Ray Tracer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a physically-based Schwarzschild black hole with Doppler-shifted accretion disk as an ECS-connected `IHittable` in the Fluint path tracer, editable via the Fluint editor with new `IFloatSlider`/`IFloatInput` UI widgets.

**Architecture:** `Schwarzschild` bends rays via RK4 geodesic integration; `BlackHole : IHittable` absorbs, emits disk light, or re-queries a geometry-only subscene with the bent exit ray (thread-safe, no self-removal needed). `BlackHoleComponent` stores ECS parameters; `GeometryMeshWorld` holds a `List<BlackHoleParams>` populated by `BlackHoleInspector` on slider change.

**Tech Stack:** C# 10, .NET 6, `Fluint.Layer.Mathematics` (Vector3/Color4), ImGuiNET (wrapped via new FloatSlider/FloatInput), existing IHittable/Material/HittableList/Emissive patterns.

---

## File Map

| Action | Path | Responsibility |
|--------|------|----------------|
| Create | `src/Fluint.Layer/UI/IFloatSlider.cs` | UI interface |
| Create | `src/Fluint.UI.Base/FloatSlider.cs` | ImGui.SliderFloat wrapper |
| Create | `src/Fluint.Layer/UI/IFloatInput.cs` | UI interface |
| Create | `src/Fluint.UI.Base/FloatInput.cs` | ImGui.InputFloat wrapper |
| Create | `src/Fluint.Graphics.Base/Components/BlackHoleComponent.cs` | ECS component |
| Create | `experimental/Fluint.Graphics.RayTracer/Physics/Schwarzschild.cs` | RK4 geodesic integrator |
| Create | `experimental/Fluint.Graphics.RayTracer/Materials/DiskMaterial.cs` | Doppler-shifted emissive material |
| Create | `experimental/Fluint.Graphics.RayTracer/Objects/BlackHole.cs` | IHittable + BlackHoleParams struct |
| Modify | `experimental/Fluint.Graphics.RayTracer/Scenes/GeometryMeshWorld.cs` | Add BlackHoles list + integrate in Rebuild() |
| Create | `src/Fluint.Editor.Base/UI/BlackHoleInspector.cs` | Editor panel, bridges component → world |

---

### Task 1: IFloatSlider + FloatSlider

**Files:**
- Create: `src/Fluint.Layer/UI/IFloatSlider.cs`
- Create: `src/Fluint.UI.Base/FloatSlider.cs`

- [ ] **Step 1: Create IFloatSlider**

```csharp
// src/Fluint.Layer/UI/IFloatSlider.cs
using System;

namespace Fluint.Layer.UI;

[Initialization(InitializationMethod.Scoped)]
public interface IFloatSlider : IModule, IGuiComponent
{
    string Label { get; set; }
    float Value { get; set; }
    float Min { get; set; }
    float Max { get; set; }
    Action<float> OnChanged { get; set; }
}
```

- [ ] **Step 2: Create FloatSlider**

```csharp
// src/Fluint.UI.Base/FloatSlider.cs
using System;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

public class FloatSlider : IFloatSlider
{
    private string _name = string.Empty;

    public string Label { get; set; } = string.Empty;
    public float Value { get; set; }
    public float Min { get; set; }
    public float Max { get; set; } = 1f;
    public Action<float> OnChanged { get; set; }

    public void Begin(string name) => _name = name;

    public void Tick()
    {
        var v = Value;
        if (ImGui.SliderFloat($"{Label}###{_name}", ref v, Min, Max))
        {
            Value = v;
            OnChanged?.Invoke(v);
        }
    }
}
```

- [ ] **Step 3: Build**

```
dotnet build src/Fluint.Layer/Fluint.Layer.csproj && dotnet build src/Fluint.UI.Base/Fluint.UI.Base.csproj
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Layer/UI/IFloatSlider.cs src/Fluint.UI.Base/FloatSlider.cs
git commit -m "feat(ui): add IFloatSlider and FloatSlider widget"
```

---

### Task 2: IFloatInput + FloatInput

**Files:**
- Create: `src/Fluint.Layer/UI/IFloatInput.cs`
- Create: `src/Fluint.UI.Base/FloatInput.cs`

- [ ] **Step 1: Create IFloatInput**

```csharp
// src/Fluint.Layer/UI/IFloatInput.cs
using System;

namespace Fluint.Layer.UI;

[Initialization(InitializationMethod.Scoped)]
public interface IFloatInput : IModule, IGuiComponent
{
    string Label { get; set; }
    float Value { get; set; }
    float Step { get; set; }
    Action<float> OnChanged { get; set; }
}
```

- [ ] **Step 2: Create FloatInput**

```csharp
// src/Fluint.UI.Base/FloatInput.cs
using System;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

public class FloatInput : IFloatInput
{
    private string _name = string.Empty;

    public string Label { get; set; } = string.Empty;
    public float Value { get; set; }
    public float Step { get; set; } = 0.1f;
    public Action<float> OnChanged { get; set; }

    public void Begin(string name) => _name = name;

    public void Tick()
    {
        var v = Value;
        if (ImGui.InputFloat($"{Label}###{_name}", ref v, Step))
        {
            Value = v;
            OnChanged?.Invoke(v);
        }
    }
}
```

- [ ] **Step 3: Build**

```
dotnet build src/Fluint.Layer/Fluint.Layer.csproj && dotnet build src/Fluint.UI.Base/Fluint.UI.Base.csproj
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Layer/UI/IFloatInput.cs src/Fluint.UI.Base/FloatInput.cs
git commit -m "feat(ui): add IFloatInput and FloatInput widget"
```

---

### Task 3: BlackHoleComponent

**Files:**
- Create: `src/Fluint.Graphics.Base/Components/BlackHoleComponent.cs`

- [ ] **Step 1: Create the Components directory and BlackHoleComponent**

```csharp
// src/Fluint.Graphics.Base/Components/BlackHoleComponent.cs
using Fluint.Layer.EntityComponentSystem;

namespace Fluint.Graphics.Base.Components;

public class BlackHoleComponent : IComponent
{
    public IEntity Entity { get; set; }

    public float SchwarzschildRadius { get; set; } = 1.0f;
    public float DiskInnerRadius     { get; set; } = 2.0f;
    public float DiskOuterRadius     { get; set; } = 6.0f;
    public float DiskBrightness      { get; set; } = 3.0f;
    public float DiskAngularVelocity { get; set; } = 0.3f;
    public float InfluenceRadius     { get; set; } = 20.0f;
}
```

- [ ] **Step 2: Build**

```
dotnet build src/Fluint.Graphics.Base/Fluint.Graphics.Base.csproj
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Fluint.Graphics.Base/Components/BlackHoleComponent.cs
git commit -m "feat(ecs): add BlackHoleComponent"
```

---

### Task 4: Schwarzschild Geodesic Integrator

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Physics/Schwarzschild.cs`

Integrates the Schwarzschild geodesic equation in isotropic Cartesian coordinates via 4th-order Runge-Kutta. The ray is expected in black-hole-local space (origin at singularity). Geodesic acceleration: `a⃗ = -1.5 * rs² / r^5 * p⃗`.

Disk crossing is detected when the y-component changes sign between consecutive steps and the XZ radius falls within [diskInner, diskOuter].

- [ ] **Step 1: Create the Physics directory and Schwarzschild.cs**

```csharp
// experimental/Fluint.Graphics.RayTracer/Physics/Schwarzschild.cs
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Physics;

public static class Schwarzschild
{
    public enum GeodesicResult { Absorbed, Escaped, DiskHit }

    public static GeodesicResult Integrate(
        Vector3 origin,
        Vector3 direction,
        float rs,
        float influenceRadius,
        float diskInner,
        float diskOuter,
        out Vector3 exitDirection,
        out Vector3 diskHitPoint)
    {
        exitDirection = direction;
        diskHitPoint = new Vector3(0f, 0f, 0f);

        var pos = origin;
        var vel = direction;
        float prevY = pos.Y;
        const int maxSteps = 1000;

        for (int i = 0; i < maxSteps; i++)
        {
            float r2 = pos.X * pos.X + pos.Y * pos.Y + pos.Z * pos.Z;
            float r  = MathF.Sqrt(r2);

            if (r > influenceRadius)
            {
                exitDirection = vel;
                return GeodesicResult.Escaped;
            }

            if (r < rs * 0.5f)
                return GeodesicResult.Absorbed;

            // Adaptive step: smaller near the singularity
            float h = 0.1f * MathF.Max(r / influenceRadius, 0.005f);

            // Disk crossing check (between previous step end and current position)
            float currY = pos.Y;
            if (i > 0 && prevY * currY < 0f)
            {
                float tCross = prevY / (prevY - currY);
                // Linearly interpolate back to the crossing point
                var crossPos = new Vector3(
                    pos.X + vel.X * h * (tCross - 1f),
                    0f,
                    pos.Z + vel.Z * h * (tCross - 1f));
                float rDisk = MathF.Sqrt(crossPos.X * crossPos.X + crossPos.Z * crossPos.Z);
                if (rDisk >= diskInner && rDisk <= diskOuter)
                {
                    diskHitPoint = crossPos;
                    return GeodesicResult.DiskHit;
                }
            }

            RK4Step(ref pos, ref vel, h, rs);
            prevY = currY;
        }

        exitDirection = vel;
        return GeodesicResult.Escaped;
    }

    private static void RK4Step(ref Vector3 pos, ref Vector3 vel, float h, float rs)
    {
        var (k1p, k1v) = Deriv(pos, vel, rs);
        var (k2p, k2v) = Deriv(
            new Vector3(pos.X + 0.5f*h*k1p.X, pos.Y + 0.5f*h*k1p.Y, pos.Z + 0.5f*h*k1p.Z),
            new Vector3(vel.X + 0.5f*h*k1v.X, vel.Y + 0.5f*h*k1v.Y, vel.Z + 0.5f*h*k1v.Z),
            rs);
        var (k3p, k3v) = Deriv(
            new Vector3(pos.X + 0.5f*h*k2p.X, pos.Y + 0.5f*h*k2p.Y, pos.Z + 0.5f*h*k2p.Z),
            new Vector3(vel.X + 0.5f*h*k2v.X, vel.Y + 0.5f*h*k2v.Y, vel.Z + 0.5f*h*k2v.Z),
            rs);
        var (k4p, k4v) = Deriv(
            new Vector3(pos.X + h*k3p.X, pos.Y + h*k3p.Y, pos.Z + h*k3p.Z),
            new Vector3(vel.X + h*k3v.X, vel.Y + h*k3v.Y, vel.Z + h*k3v.Z),
            rs);

        float inv6 = h / 6f;
        pos = new Vector3(
            pos.X + inv6 * (k1p.X + 2f*k2p.X + 2f*k3p.X + k4p.X),
            pos.Y + inv6 * (k1p.Y + 2f*k2p.Y + 2f*k3p.Y + k4p.Y),
            pos.Z + inv6 * (k1p.Z + 2f*k2p.Z + 2f*k3p.Z + k4p.Z));
        vel = new Vector3(
            vel.X + inv6 * (k1v.X + 2f*k2v.X + 2f*k3v.X + k4v.X),
            vel.Y + inv6 * (k1v.Y + 2f*k2v.Y + 2f*k3v.Y + k4v.Y),
            vel.Z + inv6 * (k1v.Z + 2f*k2v.Z + 2f*k3v.Z + k4v.Z));
    }

    private static (Vector3 dPos, Vector3 dVel) Deriv(Vector3 pos, Vector3 vel, float rs)
    {
        float r2 = pos.X * pos.X + pos.Y * pos.Y + pos.Z * pos.Z;
        float r  = MathF.Sqrt(r2);
        float r5 = r2 * r2 * r;
        float k  = -1.5f * rs * rs / r5;
        return (vel, new Vector3(pos.X * k, pos.Y * k, pos.Z * k));
    }
}
```

- [ ] **Step 2: Build**

```
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/Physics/Schwarzschild.cs
git commit -m "feat(raytracer): add Schwarzschild RK4 geodesic integrator"
```

---

### Task 5: DiskMaterial

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/DiskMaterial.cs`

Computes a procedural Doppler-shifted blackbody color. `BlackHole.Hit()` packs the incoming ray direction's X and Z components into `record.U` and `record.V` so `Emitted()` can reconstruct them.

**Doppler:** tangential disk velocity at hit radius `r` is `β = ω·r`. The dot of that tangential direction with `-rayDir` gives the radial beta. `D = sqrt((1-β)/(1+β))`. Intensity = `brightness * D^4`. Color lerps red(D≈0.3) → white-yellow(D≈1) → blue-white(D≈1.7).

- [ ] **Step 1: Create DiskMaterial**

```csharp
// experimental/Fluint.Graphics.RayTracer/Materials/DiskMaterial.cs
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Materials;

public class DiskMaterial : Material
{
    private readonly float _angularVelocity;
    private readonly float _brightness;

    public DiskMaterial(float angularVelocity, float brightness)
    {
        _angularVelocity = angularVelocity;
        _brightness = brightness;
    }

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        attenuation = default;
        scattered = default;
        return false;
    }

    public override Color4 Emitted(float u, float v, Vector3 point)
    {
        // point is the disk hit position in BH local space (y ≈ 0)
        // u = incoming rayDir.X, v = incoming rayDir.Z  (packed by BlackHole.Hit)
        float rDisk = MathF.Sqrt(point.X * point.X + point.Z * point.Z);
        if (rDisk < 1e-6f) return Color4.Black;

        // Prograde tangential direction: (-z, 0, x) / r
        float invR = 1f / rDisk;
        float tx = -point.Z * invR;
        float tz =  point.X * invR;

        // β = dot(tangential * diskSpeed, -rayDir_xz)
        float diskSpeed = _angularVelocity * rDisk;
        float beta = (tx * (-u) + tz * (-v)) * diskSpeed;
        beta = MathF.Max(-0.95f, MathF.Min(0.95f, beta));

        float D = MathF.Sqrt((1f - beta) / (1f + beta));
        float intensity = _brightness * MathF.Pow(D, 4f);

        // 3-point gradient: red (D=0.3) → white-yellow (D=1.0) → blue-white (D=1.7)
        float t = MathF.Clamp((D - 0.3f) / 1.4f, 0f, 1f);
        float r, g, b;
        if (t < 0.5f)
        {
            float s = t * 2f;
            r = 1.0f;
            g = 0.2f + 0.7f * s;
            b = 0.05f + 0.65f * s;
        }
        else
        {
            float s = (t - 0.5f) * 2f;
            r = 1.0f - 0.3f * s;
            g = 0.9f - 0.05f * s;
            b = 0.7f + 0.3f * s;
        }

        return new Color4(r * intensity, g * intensity, b * intensity, 1f);
    }
}
```

- [ ] **Step 2: Build**

```
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/Materials/DiskMaterial.cs
git commit -m "feat(raytracer): add DiskMaterial with Doppler-shifted blackbody color"
```

---

### Task 6: BlackHole IHittable

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Objects/BlackHole.cs`

`BlackHoleParams` is a plain struct defined in the same file. `BlackHole` receives a `HittableList geometryScene` that contains only the BVH of scene geometry (no other black holes), built in `GeometryMeshWorld.Rebuild()`. This makes escaped-ray re-queries completely thread-safe — no object is ever mutated.

UV packing: for `DiskHit` records, `U = ray.Direction.X` and `V = ray.Direction.Z` so `DiskMaterial.Emitted()` can compute the Doppler factor.

- [ ] **Step 1: Create the Objects directory and BlackHole.cs**

```csharp
// experimental/Fluint.Graphics.RayTracer/Objects/BlackHole.cs
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;
using Fluint.Graphics.RayTracer.Physics;

namespace Fluint.Graphics.RayTracer.Objects;

public struct BlackHoleParams
{
    public Vector3 Position;
    public float SchwarzschildRadius;
    public float DiskInnerRadius;
    public float DiskOuterRadius;
    public float DiskBrightness;
    public float DiskAngularVelocity;
    public float InfluenceRadius;
}

public class BlackHole : IHittable
{
    private readonly BlackHoleParams _p;
    private readonly HittableList _geometryScene;
    private readonly Material _absorb;
    private readonly DiskMaterial _disk;

    public BlackHole(BlackHoleParams p, HittableList geometryScene)
    {
        _p = p;
        _geometryScene = geometryScene;
        _absorb = new Emissive(Color4.Black);
        _disk   = new DiskMaterial(p.DiskAngularVelocity, p.DiskBrightness);
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;

        // Early-out: ray line never comes within influence radius
        float tcx = ((_p.Position.X - ray.Position.X) * ray.Direction.X)
                  + ((_p.Position.Y - ray.Position.Y) * ray.Direction.Y)
                  + ((_p.Position.Z - ray.Position.Z) * ray.Direction.Z);
        float dx = ray.Position.X + ray.Direction.X * tcx - _p.Position.X;
        float dy = ray.Position.Y + ray.Direction.Y * tcx - _p.Position.Y;
        float dz = ray.Position.Z + ray.Direction.Z * tcx - _p.Position.Z;
        if (dx*dx + dy*dy + dz*dz > _p.InfluenceRadius * _p.InfluenceRadius)
            return false;

        // Transform to BH local space
        var localOrigin = new Vector3(
            ray.Position.X - _p.Position.X,
            ray.Position.Y - _p.Position.Y,
            ray.Position.Z - _p.Position.Z);

        var result = Schwarzschild.Integrate(
            localOrigin, ray.Direction,
            _p.SchwarzschildRadius, _p.InfluenceRadius,
            _p.DiskInnerRadius, _p.DiskOuterRadius,
            out var exitDir,
            out var diskHit);

        switch (result)
        {
            case Schwarzschild.GeodesicResult.Absorbed:
                record = new HitRecord { T = tMin, Point = ray.Position, Material = _absorb };
                record.SetFaceNormal(ray, new Vector3(-ray.Direction.X, -ray.Direction.Y, -ray.Direction.Z));
                return true;

            case Schwarzschild.GeodesicResult.DiskHit:
                var worldDiskHit = new Vector3(
                    diskHit.X + _p.Position.X,
                    diskHit.Y + _p.Position.Y,
                    diskHit.Z + _p.Position.Z);
                record = new HitRecord
                {
                    T        = tMin,
                    Point    = worldDiskHit,
                    Normal   = new Vector3(0f, 1f, 0f),
                    U        = ray.Direction.X,   // packed for DiskMaterial
                    V        = ray.Direction.Z,
                    Material = _disk
                };
                record.SetFaceNormal(ray, new Vector3(0f, 1f, 0f));
                return true;

            case Schwarzschild.GeodesicResult.Escaped:
                var bentRay = new TracerRay(ray.Position, exitDir, ray.Time);
                return _geometryScene.Hit(bentRay, tMin, tMax, out record);

            default:
                return false;
        }
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        float r = _p.InfluenceRadius;
        box = new AABB(
            new Vector3(_p.Position.X - r, _p.Position.Y - r, _p.Position.Z - r),
            new Vector3(_p.Position.X + r, _p.Position.Y + r, _p.Position.Z + r));
        return true;
    }
}
```

- [ ] **Step 2: Build**

```
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/Objects/BlackHole.cs
git commit -m "feat(raytracer): add BlackHole IHittable with Schwarzschild geodesic tracing"
```

---

### Task 7: Integrate BlackHoles into GeometryMeshWorld

**Files:**
- Modify: `experimental/Fluint.Graphics.RayTracer/Scenes/GeometryMeshWorld.cs`

Two changes:
1. Make `Rebuild()` public so the inspector can trigger it.
2. Add `public List<BlackHoleParams> BlackHoles { get; } = new();` and a post-BVH pass that builds a geometry-only subscene and adds `BlackHole` objects to `Objects`.

- [ ] **Step 1: Read the current file**

Read `experimental/Fluint.Graphics.RayTracer/Scenes/GeometryMeshWorld.cs` to confirm exact current state before editing.

- [ ] **Step 2: Add using + BlackHoles property**

At the top of the file, add this using alongside the existing ones:
```csharp
using System.Collections.Generic;  // already present — verify
using Fluint.Graphics.RayTracer.Objects;
```

After the `_versions` field declaration, add:
```csharp
public List<BlackHoleParams> BlackHoles { get; } = new();
```

- [ ] **Step 3: Make Rebuild() public**

Change:
```csharp
private void Rebuild()
```
to:
```csharp
public void Rebuild()
```

- [ ] **Step 4: Add black hole pass at the end of Rebuild()**

Replace the final block of `Rebuild()`:
```csharp
        if (Objects.Count > 0)
        {
            var bvh = new BVHNode(Objects, 0f, 1f);
            Objects.Clear();
            Objects.Add(bvh);
        }

        Camera = FitCamera(aabbMin, aabbMax);
```
with:
```csharp
        var geometryScene = new HittableList();
        if (Objects.Count > 0)
        {
            var bvh = new BVHNode(Objects, 0f, 1f);
            Objects.Clear();
            Objects.Add(bvh);
            geometryScene.Add(bvh);   // subscene for escaped-ray queries
        }

        foreach (var bhp in BlackHoles)
            Objects.Add(new BlackHole(bhp, geometryScene));

        Camera = FitCamera(aabbMin, aabbMax);
```

- [ ] **Step 5: Build**

```
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```
Expected: Build succeeded, 0 errors.

- [ ] **Step 6: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/Scenes/GeometryMeshWorld.cs
git commit -m "feat(raytracer): integrate BlackHole objects into GeometryMeshWorld.Rebuild()"
```

---

### Task 8: BlackHoleInspector Editor Panel

**Files:**
- Create: `src/Fluint.Editor.Base/UI/BlackHoleInspector.cs`

Holds a reference to `GeometryMeshWorld` and a `BlackHoleComponent`. Five `IFloatSlider` instances (injected via constructor). On any `OnChanged`, syncs slider values back to the component, updates `world.BlackHoles[0]`, and calls `world.Rebuild()`.

Position is hardcoded to `Vector3.Zero` for now — attach an entity transform to `BlackHoleParams.Position` as a future enhancement when you need to move the black hole in the scene.

- [ ] **Step 1: Check whether Fluint.Editor.Base already references Fluint.Graphics.RayTracer**

```
grep -r "RayTracer" src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
If no match, add to `src/Fluint.Editor.Base/Fluint.Editor.Base.csproj` inside the first `<ItemGroup>`:
```xml
<ProjectReference Include="../../experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj" />
<ProjectReference Include="../../src/Fluint.Graphics.Base/Fluint.Graphics.Base.csproj" />
```

- [ ] **Step 2: Create BlackHoleInspector**

```csharp
// src/Fluint.Editor.Base/UI/BlackHoleInspector.cs
using Fluint.Graphics.Base.Components;
using Fluint.Graphics.RayTracer.Objects;
using Fluint.Graphics.RayTracer.Scenes;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Base.UI;

public class BlackHoleInspector : IGuiComponent
{
    private readonly GeometryMeshWorld _world;
    private readonly BlackHoleComponent _component;

    private readonly IFloatSlider _rsSlider;
    private readonly IFloatSlider _diskInnerSlider;
    private readonly IFloatSlider _diskOuterSlider;
    private readonly IFloatSlider _brightnessSlider;
    private readonly IFloatSlider _angularVelocitySlider;

    public BlackHoleInspector(
        GeometryMeshWorld world,
        BlackHoleComponent component,
        IFloatSlider rsSlider,
        IFloatSlider diskInnerSlider,
        IFloatSlider diskOuterSlider,
        IFloatSlider brightnessSlider,
        IFloatSlider angularVelocitySlider)
    {
        _world = world;
        _component = component;
        _rsSlider = rsSlider;
        _diskInnerSlider = diskInnerSlider;
        _diskOuterSlider = diskOuterSlider;
        _brightnessSlider = brightnessSlider;
        _angularVelocitySlider = angularVelocitySlider;

        _rsSlider.Label = "Schwarzschild Radius";
        _rsSlider.Min = 0.1f; _rsSlider.Max = 10f;
        _rsSlider.Value = component.SchwarzschildRadius;
        _rsSlider.OnChanged = _ => SyncAndRebuild();

        _diskInnerSlider.Label = "Disk Inner Radius";
        _diskInnerSlider.Min = 0.5f; _diskInnerSlider.Max = 20f;
        _diskInnerSlider.Value = component.DiskInnerRadius;
        _diskInnerSlider.OnChanged = _ => SyncAndRebuild();

        _diskOuterSlider.Label = "Disk Outer Radius";
        _diskOuterSlider.Min = 1f; _diskOuterSlider.Max = 40f;
        _diskOuterSlider.Value = component.DiskOuterRadius;
        _diskOuterSlider.OnChanged = _ => SyncAndRebuild();

        _brightnessSlider.Label = "Disk Brightness";
        _brightnessSlider.Min = 0f; _brightnessSlider.Max = 20f;
        _brightnessSlider.Value = component.DiskBrightness;
        _brightnessSlider.OnChanged = _ => SyncAndRebuild();

        _angularVelocitySlider.Label = "Angular Velocity (c)";
        _angularVelocitySlider.Min = 0f; _angularVelocitySlider.Max = 0.95f;
        _angularVelocitySlider.Value = component.DiskAngularVelocity;
        _angularVelocitySlider.OnChanged = _ => SyncAndRebuild();
    }

    public void Begin(string name)
    {
        _rsSlider.Begin($"{name}_rs");
        _diskInnerSlider.Begin($"{name}_di");
        _diskOuterSlider.Begin($"{name}_do");
        _brightnessSlider.Begin($"{name}_br");
        _angularVelocitySlider.Begin($"{name}_av");
    }

    public void Tick()
    {
        _rsSlider.Tick();
        _diskInnerSlider.Tick();
        _diskOuterSlider.Tick();
        _brightnessSlider.Tick();
        _angularVelocitySlider.Tick();
    }

    private void SyncAndRebuild()
    {
        _component.SchwarzschildRadius = _rsSlider.Value;
        _component.DiskInnerRadius     = _diskInnerSlider.Value;
        _component.DiskOuterRadius     = _diskOuterSlider.Value;
        _component.DiskBrightness      = _brightnessSlider.Value;
        _component.DiskAngularVelocity = _angularVelocitySlider.Value;

        var p = new BlackHoleParams
        {
            Position            = new Vector3(0f, 0f, 0f),
            SchwarzschildRadius = _component.SchwarzschildRadius,
            DiskInnerRadius     = _component.DiskInnerRadius,
            DiskOuterRadius     = _component.DiskOuterRadius,
            DiskBrightness      = _component.DiskBrightness,
            DiskAngularVelocity = _component.DiskAngularVelocity,
            InfluenceRadius     = _component.InfluenceRadius
        };

        if (_world.BlackHoles.Count == 0)
            _world.BlackHoles.Add(p);
        else
            _world.BlackHoles[0] = p;

        _world.Rebuild();
    }
}
```

- [ ] **Step 3: Build**

```
dotnet build src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
```
Expected: Build succeeded, 0 errors. If the project doesn't reference `Fluint.Graphics.RayTracer`, go back and add the `<ProjectReference>` from Step 1.

- [ ] **Step 4: Commit**

```bash
git add src/Fluint.Editor.Base/UI/BlackHoleInspector.cs src/Fluint.Editor.Base/Fluint.Editor.Base.csproj
git commit -m "feat(editor): add BlackHoleInspector panel with Fluint UI sliders"
```

---

## Manual Smoke Test

Once all tasks are complete, verify end-to-end in the editor:

1. Open the editor and switch to the ray tracer view (`GeometryMeshWorld`).
2. Instantiate a `BlackHoleComponent` with defaults, attach it to an entity at the scene origin.
3. Open `BlackHoleInspector`, wire it to the world and component.
4. Render a frame — you should see a black circle (event horizon shadow) surrounded by a bright lensing ring.
5. Drag **Disk Brightness** to 5 — the accretion disk should appear around the black hole, blue-white on one side, orange-red on the other.
6. Drag **Schwarzschild Radius** up — the shadow grows.
7. Drag **Angular Velocity** to 0 — disk color should become uniform (no Doppler shift, D=1 everywhere).
