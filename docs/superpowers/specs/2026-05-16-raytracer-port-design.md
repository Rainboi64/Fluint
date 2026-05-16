# Ray Tracer Port — Design Spec
**Date:** 2026-05-16  
**Project:** `experimental/Fluint.Graphics.RayTracer`  
**Source:** [Rainboi64/RayTracer](https://github.com/Rainboi64/RayTracer)

---

## Goal

Port the Monte Carlo path tracer into the existing empty `Fluint.Graphics.RayTracer` project. The ray tracer runs on a background thread, renders to a CPU pixel buffer, uploads to a Fluint `ITexture` each frame, and shows in an editor panel via `IContainer` + `ITextureView`. No platform-dependent libraries — only `Fluint.Layer` math and graphics APIs.

---

## Architecture

### Layers

```
Core           — pure math, no Fluint module deps
Materials      — material + procedural texture types
Geometry       — IHittable scene primitives
Camera         — TracerCamera with DoF and motion blur
Scenes         — World base class + bundled scenes
Rendering      — tile-based path tracing engine
Integration    — Fluint IModule/IJob wiring
Helpers        — math utilities (random, reflect, refract)
```

### File Layout

```
experimental/Fluint.Graphics.RayTracer/
├── Core/
│   ├── TracerRay.cs           Ray struct: Position, Direction, Time + At(float t)
│   ├── HitRecord.cs           Hit data: point, normal, t, uv, front-face, material
│   ├── IHittable.cs           interface IHittable { bool Hit(...); bool BoundingBox(...); }
│   ├── AABB.cs                Axis-aligned bounding box with Hit() slab test
│   ├── HittableList.cs        IList<IHittable> + IHittable composite
│   ├── BVHNode.cs             Binary BVH acceleration tree built at scene start
│   └── Canvas.cs              Color4[] CPU pixel buffer + sample accumulator
├── Materials/
│   ├── IProceduralTexture.cs  Color4 Value(float u, float v, Vector3 p)
│   ├── SolidColor.cs
│   ├── CheckerTexture.cs
│   ├── NoiseTexture.cs
│   ├── PerlinNoise.cs
│   ├── Material.cs            abstract: bool Scatter(...); Color4 Emitted(u,v,p)
│   ├── Lambertian.cs          cosine-weighted diffuse, uses IProceduralTexture
│   ├── Metal.cs               specular reflection + fuzz
│   ├── Dielectric.cs          refraction + Schlick reflectance
│   └── Emissive.cs            area light, no scatter
├── Geometry/
│   ├── Sphere.cs              spherical UV mapping
│   ├── MovingSphere.cs        time-lerped center
│   ├── Box.cs                 6-rect axis-aligned box
│   ├── XYRect.cs / XZRect.cs / YZRect.cs
│   ├── ConstantMedium.cs      volumetric fog/smoke
│   ├── Translate.cs           position offset wrapper
│   └── RotateY.cs             Y-axis rotation wrapper
├── Camera/
│   └── TracerCamera.cs        LookFrom/LookAt/vUp/vFOV/aperture/focus; GetRay(s,t)
├── Scenes/
│   ├── World.cs               HittableList + TracerCamera; abstract Start()/Update()
│   ├── CornellBox.cs          classic Cornell box (default scene)
│   └── TwoSpheres.cs          simple two-sphere test
├── Rendering/
│   └── RayTracerRenderer.cs   tile scheduler, Parallel.ForEach tiles, TraceColor() recursion
├── Integration/
│   ├── IRayTracerPanel.cs     [Module][Initialization(Scoped)] IModule
│   ├── RayTracerPanel.cs      creates IContainer+ITextureView+ITexture; owns bg thread
│   └── RayTracerJob.cs        IJob [WindowRender, Priority 50]; lazy-init + per-frame upload
└── Helpers/
    └── RayMath.cs             RandomFloat, RandomInUnitSphere, RandomInUnitDisk,
                               Reflect, Refract, Schlick, SurroundingBox
```

---

## Threading Model

```
Background Thread (System.Threading.Thread, IsBackground=true)
  RayTracerRenderer
    ├── splits image into NxN tiles
    ├── Parallel.ForEach tiles (up to Environment.ProcessorCount-1 threads)
    ├── each tile: shoots SamplesPerPixel rays per pixel, max MaxDepth bounces
    └── on full frame ready: lock(_lock) → copy Color4[] → Convert to byte[] RGBA8
                             → Interlocked.Exchange ref _readyBuffer

Main Thread  (JobSchedule.WindowRender)
  RayTracerJob.Start(args)
    ├── first call: _panel ??= CreateScoped; panel.Initialize(uiLayer, graphicsFactory)
    └── every call: panel.Tick()
                      ├── swap _readyBuffer (Interlocked.Exchange → null)
                      └── if not null: texture.SetData<byte>(readyBuffer)
```

`ITexture.SetData<byte>()` maps to `GL.TexImage2D(..., PixelType.UnsignedByte, data)`. Since `WindowRender` is already on the GL main thread, no `IWindow.Enqueue()` is needed.

Color conversion: `(byte)(MathF.Sqrt(Math.Clamp(c.Red, 0f, 1f)) * 255f)` — sqrt is gamma-2 correction.

---

## Fluint Module Interface

```csharp
[Module("RayTracerPanel", "CPU path tracer render panel")]
[Initialization(InitializationMethod.Scoped)]
public interface IRayTracerPanel : IModule
{
    int Width { get; set; }
    int Height { get; set; }
    int SamplesPerPixel { get; set; }
    int MaxDepth { get; set; }
    World Scene { get; set; }
    void Initialize(IUILayer layer, IGraphicsFactory factory);
    void Tick();
}
```

`RayTracerJob : IJob` follows the `FpsJob` lazy-init pattern. It receives `IWindow` from `args.Invoker`, pulls `UILayer` and `GraphicsFactory` from `ModulePacket`.

---

## Math Mapping (no OpenTK)

| Reference type | Fluint replacement |
|---|---|
| `OpenTK.Vector3` | `Fluint.Layer.Mathematics.Vector3` |
| `OpenTK.Color4` | `Fluint.Layer.Mathematics.Color4` |
| `Ray(o, d)` | `TracerRay` — local struct wrapping `Vector3 Position, Direction, float Time` |
| `Random.NextDouble()` | `System.Random` thread-local instances |
| `Math.Clamp / MathF.*` | BCL, no change |

`TracerRay.At(float t)` computes `Position + Direction * t`.

---

## UI

- **Panel:** `IContainer` titled `"Ray Tracer"`, non-resizable, no scrollbar
- **Child:** `ITextureView` sized to match render dimensions
- **Texture:** created via `ITextureFactory.CreateTexture(width, height)` — default RGBA8 GL texture

The container is registered as `layer.Controls["ray_tracer"] = container` in `Initialize()`.

---

## Scenes Included

| Class | Description |
|---|---|
| `CornellBox` | Default. Classic Cornell box with two boxes, area lights |
| `TwoSpheres` | Two checker-textured spheres, good for quick test |

Adding scenes: extend `World`, override `Start()` to populate the `HittableList` and set `Camera`.

---

## .csproj Changes

No new `<ProjectReference>` needed — `Fluint.Layer` already covers `IModule`, `IJob`, `ITexture`, `ITextureFactory`, `IGraphicsFactory`, `IContainer`, `ITextureView`, `IUILayer`, `IWindow`, `Vector3`, `Color4`.

Add the project to `Fluint.sln`.

---

## Non-Goals

- No GPU ray tracing (stays CPU)
- No ImageTexture loading (drops platform-dependent image decoder; SolidColor/Checker/Noise textures only)
- No scene editing UI (display only)
- No saving render output to disk
