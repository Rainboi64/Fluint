# Ray Tracer Port Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Port the Rainboi64/RayTracer Monte Carlo path tracer into `experimental/Fluint.Graphics.RayTracer/`, rendering on a background thread to a Fluint `ITexture`, displayed in an editor panel via `IContainer` + `ITextureView`.

**Architecture:** Pure CPU path tracer running on a dedicated `System.Threading.Thread`. Tile-based `Parallel.ForEach` per frame. Completed `byte[]` RGBA8 frames published via `Interlocked.Exchange`; `RayTracerJob` (JobSchedule.WindowRender) consumes and uploads to `ITexture.SetData<byte>()` on the GL main thread. Editor panel registered into `IUILayer.Controls`.

**Tech Stack:** C# 10 / net6.0, `Fluint.Layer` only (no new project references). `Fluint.Layer.Mathematics` for `Vector3`, `Color4`. `Fluint.Layer.Graphics.API` for `ITexture`, `ITextureFactory`, `IGraphicsFactory`. `Fluint.Layer.UI` for `IContainer`, `ITextureView`, `IUILayer`. `Fluint.Layer.Jobs` for `IJob`.

**Key APIs to know:**
- `Vector3.Dot(a,b)`, `Vector3.Cross(a,b)`, `Vector3.Normalize(v)` — static methods
- `v.Length()`, `v.LengthSquared()` — instance methods
- Operators: `v + v`, `v - v`, `v * float`, `float * v`, `v / float`, `-v` — all defined
- `Color4(float r, float g, float b, float a)` — RGBA constructor
- `IContainer` extends `IDictionary<string, IGuiComponent>` — add children with `container["key"] = child`
- `IGuiComponent.Begin(string name)` must be called on every component after creation
- `layer.Controls["key"] = control` to register with UILayer
- `packet.CreateScoped<T>()` to resolve modules
- `ITextureFactory.CreateTexture(width, height)` — RGBA8 GL texture, no format arg needed

---

### Task 1: Project setup + math helpers

**Files:**
- Verify: `experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj`
- Create: `experimental/Fluint.Graphics.RayTracer/Helpers/RayMath.cs`

- [ ] **Step 1: Verify the .csproj is correct**

Read `experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj`. It should already contain `<ProjectReference Include="..\..\src\Fluint.Layer\Fluint.Layer.csproj"/>` and `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`. If correct, no changes needed.

- [ ] **Step 2: Create the helpers file**

Create `experimental/Fluint.Graphics.RayTracer/Helpers/RayMath.cs`:

```csharp
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Helpers;

public static class RayMath
{
    [ThreadStatic]
    private static Random? _rng;
    private static Random Rng => _rng ??= new Random();

    public static float RandomFloat() => (float)Rng.NextDouble();
    public static float RandomFloat(float min, float max) => min + (max - min) * RandomFloat();

    public static Vector3 RandomVec3() => new(RandomFloat(), RandomFloat(), RandomFloat());
    public static Vector3 RandomVec3(float min, float max) =>
        new(RandomFloat(min, max), RandomFloat(min, max), RandomFloat(min, max));

    public static Vector3 RandomInUnitSphere()
    {
        while (true)
        {
            var p = RandomVec3(-1f, 1f);
            if (p.LengthSquared() < 1f) return p;
        }
    }

    public static Vector3 RandomUnitVector() => Vector3.Normalize(RandomInUnitSphere());

    public static Vector3 RandomInHemisphere(Vector3 normal)
    {
        var v = RandomInUnitSphere();
        return Vector3.Dot(v, normal) > 0f ? v : -v;
    }

    public static Vector3 RandomInUnitDisk()
    {
        while (true)
        {
            var p = new Vector3(RandomFloat(-1f, 1f), RandomFloat(-1f, 1f), 0f);
            if (p.LengthSquared() < 1f) return p;
        }
    }

    public static Vector3 Reflect(Vector3 v, Vector3 n) => v - 2f * Vector3.Dot(v, n) * n;

    public static Vector3 Refract(Vector3 uv, Vector3 n, float etaiOverEtat)
    {
        float cosTheta = MathF.Min(Vector3.Dot(-uv, n), 1f);
        var rOutPerp = etaiOverEtat * (uv + cosTheta * n);
        var rOutParallel = -MathF.Sqrt(MathF.Abs(1f - rOutPerp.LengthSquared())) * n;
        return rOutPerp + rOutParallel;
    }

    public static float Reflectance(float cosine, float refIdx)
    {
        float r0 = (1f - refIdx) / (1f + refIdx);
        r0 *= r0;
        return r0 + (1f - r0) * MathF.Pow(1f - cosine, 5f);
    }

    public static bool NearZero(Vector3 v)
    {
        const float s = 1e-8f;
        return MathF.Abs(v.X) < s && MathF.Abs(v.Y) < s && MathF.Abs(v.Z) < s;
    }

    public static byte GammaToByte(float v) =>
        (byte)(MathF.Sqrt(Math.Clamp(v, 0f, 1f)) * 255f + 0.5f);
}
```

- [ ] **Step 3: Build to verify**

```bash
cd /Users/yaman/Developer/Fluint
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 4: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): project setup + RayMath helpers"
```

---

### Task 2: Core types — TracerRay, HitRecord, IHittable, AABB, Canvas

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Core/TracerRay.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Core/HitRecord.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Core/IHittable.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Core/AABB.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Core/Canvas.cs`

- [ ] **Step 1: Create TracerRay.cs**

```csharp
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Core;

public struct TracerRay
{
    public Vector3 Position;
    public Vector3 Direction;
    public float Time;

    public TracerRay(Vector3 position, Vector3 direction, float time = 0f)
    {
        Position = position;
        Direction = direction;
        Time = time;
    }

    public Vector3 At(float t) => Position + Direction * t;
}
```

- [ ] **Step 2: Create HitRecord.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Core;

public class HitRecord
{
    public Vector3 Point;
    public Vector3 Normal;
    public float T;
    public float U;
    public float V;
    public bool FrontFace;
    public Material? Material;

    public void SetFaceNormal(TracerRay ray, Vector3 outwardNormal)
    {
        FrontFace = Vector3.Dot(ray.Direction, outwardNormal) < 0f;
        Normal = FrontFace ? outwardNormal : -outwardNormal;
    }
}
```

- [ ] **Step 3: Create IHittable.cs**

```csharp
namespace Fluint.Graphics.RayTracer.Core;

public interface IHittable
{
    bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record);
    bool BoundingBox(float time0, float time1, out AABB box);
}
```

- [ ] **Step 4: Create AABB.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Core;

public struct AABB
{
    public Vector3 Min;
    public Vector3 Max;

    public AABB(Vector3 min, Vector3 max) { Min = min; Max = max; }

    public bool Hit(TracerRay ray, float tMin, float tMax)
    {
        for (int a = 0; a < 3; a++)
        {
            float invD = 1f / GetComponent(ray.Direction, a);
            float t0 = (GetComponent(Min, a) - GetComponent(ray.Position, a)) * invD;
            float t1 = (GetComponent(Max, a) - GetComponent(ray.Position, a)) * invD;
            if (invD < 0f) (t0, t1) = (t1, t0);
            tMin = t0 > tMin ? t0 : tMin;
            tMax = t1 < tMax ? t1 : tMax;
            if (tMax <= tMin) return false;
        }
        return true;
    }

    public static AABB Surrounding(AABB a, AABB b) => new(
        new Vector3(Math.Min(a.Min.X, b.Min.X), Math.Min(a.Min.Y, b.Min.Y), Math.Min(a.Min.Z, b.Min.Z)),
        new Vector3(Math.Max(a.Max.X, b.Max.X), Math.Max(a.Max.Y, b.Max.Y), Math.Max(a.Max.Z, b.Max.Z))
    );

    private static float GetComponent(Vector3 v, int i) => i switch { 0 => v.X, 1 => v.Y, _ => v.Z };
}
```

- [ ] **Step 5: Create Canvas.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Core;

public class Canvas
{
    private readonly Color4[] _accum;
    private readonly int[] _counts;

    public int Width { get; }
    public int Height { get; }

    public Canvas(int width, int height)
    {
        Width = width;
        Height = height;
        _accum = new Color4[width * height];
        _counts = new int[width * height];
    }

    public void AddSample(int x, int y, Color4 color)
    {
        int i = y * Width + x;
        _accum[i].Red += color.Red;
        _accum[i].Green += color.Green;
        _accum[i].Blue += color.Blue;
        _counts[i]++;
    }

    public Color4[] GetAveraged()
    {
        var result = new Color4[_accum.Length];
        for (int i = 0; i < _accum.Length; i++)
        {
            int n = Math.Max(1, _counts[i]);
            result[i] = new Color4(_accum[i].Red / n, _accum[i].Green / n, _accum[i].Blue / n, 1f);
        }
        return result;
    }

    public void Clear()
    {
        Array.Clear(_accum, 0, _accum.Length);
        Array.Clear(_counts, 0, _counts.Length);
    }
}
```

- [ ] **Step 6: Build**

```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors. (HitRecord references Materials.Material which doesn't exist yet — if it errors, make `Material?` a forward reference by adding a stub: create `Materials/Material.cs` with just `namespace Fluint.Graphics.RayTracer.Materials; public abstract class Material { }` temporarily.)

- [ ] **Step 7: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): core types — TracerRay, HitRecord, IHittable, AABB, Canvas"
```

---

### Task 3: HittableList and BVHNode

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Core/HittableList.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Core/BVHNode.cs`

- [ ] **Step 1: Create HittableList.cs**

```csharp
using System.Collections.Generic;

namespace Fluint.Graphics.RayTracer.Core;

public class HittableList : IHittable
{
    protected readonly List<IHittable> Objects = new();

    public void Add(IHittable obj) => Objects.Add(obj);
    public void Clear() => Objects.Clear();

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float closest = tMax;
        bool hit = false;

        foreach (var obj in Objects)
        {
            if (obj.Hit(ray, tMin, closest, out var temp))
            {
                hit = true;
                closest = temp!.T;
                record = temp;
            }
        }
        return hit;
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        box = default;
        if (Objects.Count == 0) return false;

        bool first = true;
        foreach (var obj in Objects)
        {
            if (!obj.BoundingBox(time0, time1, out var temp)) return false;
            box = first ? temp : AABB.Surrounding(box, temp);
            first = false;
        }
        return true;
    }
}
```

- [ ] **Step 2: Create BVHNode.cs**

```csharp
using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Graphics.RayTracer.Core;

public class BVHNode : IHittable
{
    private readonly IHittable _left;
    private readonly IHittable _right;
    private readonly AABB _box;

    public BVHNode(IList<IHittable> objects, float time0, float time1)
        : this(objects, 0, objects.Count, time0, time1, new Random()) { }

    private BVHNode(IList<IHittable> objects, int start, int end, float time0, float time1, Random rng)
    {
        int axis = rng.Next(3);
        int span = end - start;

        if (span == 1)
        {
            _left = _right = objects[start];
        }
        else if (span == 2)
        {
            bool inOrder = BoxMin(objects[start], axis) <= BoxMin(objects[start + 1], axis);
            _left  = inOrder ? objects[start]     : objects[start + 1];
            _right = inOrder ? objects[start + 1] : objects[start];
        }
        else
        {
            var slice = objects.Skip(start).Take(span).OrderBy(o => BoxMin(o, axis)).ToList();
            int mid = span / 2;
            _left  = new BVHNode(slice, 0,   mid,  time0, time1, rng);
            _right = new BVHNode(slice, mid, span, time0, time1, rng);
        }

        _left.BoundingBox(time0, time1, out var bl);
        _right.BoundingBox(time0, time1, out var br);
        _box = AABB.Surrounding(bl, br);
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        if (!_box.Hit(ray, tMin, tMax)) return false;

        bool hitLeft  = _left.Hit(ray, tMin, tMax, out record);
        bool hitRight = _right.Hit(ray, tMin, hitLeft ? record!.T : tMax, out var rr);

        if (hitRight) record = rr;
        return hitLeft || hitRight;
    }

    public bool BoundingBox(float time0, float time1, out AABB box) { box = _box; return true; }

    private static float BoxMin(IHittable obj, int axis)
    {
        obj.BoundingBox(0f, 0f, out var b);
        return axis switch { 0 => b.Min.X, 1 => b.Min.Y, _ => b.Min.Z };
    }
}
```

- [ ] **Step 3: Build**

```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 4: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): HittableList + BVH acceleration"
```

---

### Task 4: Materials

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/IProceduralTexture.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/Material.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/SolidColor.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/CheckerTexture.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/PerlinNoise.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/NoiseTexture.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/Lambertian.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/Metal.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/Dielectric.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/Emissive.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Materials/Isotropic.cs`

- [ ] **Step 1: Create IProceduralTexture.cs**

```csharp
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public interface IProceduralTexture
{
    Color4 Value(float u, float v, Vector3 point);
}
```

- [ ] **Step 2: Create Material.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Materials;

public abstract class Material
{
    public abstract bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered);

    public virtual Color4 Emitted(float u, float v, Vector3 point) => Color4.Black;
}
```

- [ ] **Step 3: Create SolidColor.cs**

```csharp
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class SolidColor : IProceduralTexture
{
    private readonly Color4 _color;

    public SolidColor(Color4 color) => _color = color;
    public SolidColor(float r, float g, float b) => _color = new Color4(r, g, b, 1f);

    public Color4 Value(float u, float v, Vector3 point) => _color;
}
```

- [ ] **Step 4: Create CheckerTexture.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class CheckerTexture : IProceduralTexture
{
    private readonly IProceduralTexture _even;
    private readonly IProceduralTexture _odd;

    public CheckerTexture(IProceduralTexture even, IProceduralTexture odd)
        { _even = even; _odd = odd; }

    public CheckerTexture(Color4 even, Color4 odd)
        : this(new SolidColor(even), new SolidColor(odd)) { }

    public Color4 Value(float u, float v, Vector3 point)
    {
        float s = MathF.Sin(10f * point.X) * MathF.Sin(10f * point.Y) * MathF.Sin(10f * point.Z);
        return s < 0f ? _odd.Value(u, v, point) : _even.Value(u, v, point);
    }
}
```

- [ ] **Step 5: Create PerlinNoise.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class PerlinNoise
{
    private const int N = 256;
    private readonly Vector3[] _ranVec = new Vector3[N];
    private readonly int[] _permX, _permY, _permZ;

    public PerlinNoise(Random rng)
    {
        for (int i = 0; i < N; i++)
            _ranVec[i] = Vector3.Normalize(new Vector3(
                -1f + 2f * (float)rng.NextDouble(),
                -1f + 2f * (float)rng.NextDouble(),
                -1f + 2f * (float)rng.NextDouble()));

        _permX = Perm(rng);
        _permY = Perm(rng);
        _permZ = Perm(rng);
    }

    public float Noise(Vector3 p)
    {
        float u = p.X - MathF.Floor(p.X);
        float v = p.Y - MathF.Floor(p.Y);
        float w = p.Z - MathF.Floor(p.Z);
        int i = (int)MathF.Floor(p.X);
        int j = (int)MathF.Floor(p.Y);
        int k = (int)MathF.Floor(p.Z);

        var c = new Vector3[2, 2, 2];
        for (int di = 0; di < 2; di++)
        for (int dj = 0; dj < 2; dj++)
        for (int dk = 0; dk < 2; dk++)
            c[di, dj, dk] = _ranVec[_permX[(i+di)&255] ^ _permY[(j+dj)&255] ^ _permZ[(k+dk)&255]];

        return TrilinearInterp(c, u, v, w);
    }

    public float Turbulence(Vector3 p, int depth = 7)
    {
        float accum = 0f, weight = 1f;
        for (int i = 0; i < depth; i++)
        {
            accum += weight * Noise(p);
            weight *= 0.5f;
            p = p * 2f;
        }
        return MathF.Abs(accum);
    }

    private static float TrilinearInterp(Vector3[,,] c, float u, float v, float w)
    {
        float uu = u*u*(3f - 2f*u), vv = v*v*(3f - 2f*v), ww = w*w*(3f - 2f*w);
        float accum = 0f;
        for (int i = 0; i < 2; i++)
        for (int j = 0; j < 2; j++)
        for (int k = 0; k < 2; k++)
        {
            var wv = new Vector3(u - i, v - j, w - k);
            accum += (i*uu + (1-i)*(1-uu)) * (j*vv + (1-j)*(1-vv)) * (k*ww + (1-k)*(1-ww))
                     * Vector3.Dot(c[i,j,k], wv);
        }
        return accum;
    }

    private static int[] Perm(Random rng)
    {
        var p = new int[N];
        for (int i = 0; i < N; i++) p[i] = i;
        for (int i = N-1; i > 0; i--)
        {
            int t = rng.Next(i+1);
            (p[i], p[t]) = (p[t], p[i]);
        }
        return p;
    }
}
```

- [ ] **Step 6: Create NoiseTexture.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.RayTracer.Materials;

public class NoiseTexture : IProceduralTexture
{
    private readonly PerlinNoise _noise = new(new Random());
    private readonly float _scale;

    public NoiseTexture(float scale = 1f) => _scale = scale;

    public Color4 Value(float u, float v, Vector3 point)
    {
        float n = 0.5f * (1f + MathF.Sin(_scale * point.Z + 10f * _noise.Turbulence(point)));
        return new Color4(n, n, n, 1f);
    }
}
```

- [ ] **Step 7: Create Lambertian.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Lambertian : Material
{
    private readonly IProceduralTexture _albedo;

    public Lambertian(Color4 color) => _albedo = new SolidColor(color);
    public Lambertian(IProceduralTexture texture) => _albedo = texture;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        var dir = record.Normal + RayMath.RandomUnitVector();
        if (RayMath.NearZero(dir)) dir = record.Normal;
        scattered = new TracerRay(record.Point, dir, rayIn.Time);
        attenuation = _albedo.Value(record.U, record.V, record.Point);
        return true;
    }
}
```

- [ ] **Step 8: Create Metal.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Metal : Material
{
    private readonly Color4 _albedo;
    private readonly float _fuzz;

    public Metal(Color4 albedo, float fuzz) { _albedo = albedo; _fuzz = Math.Min(fuzz, 1f); }

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        var reflected = RayMath.Reflect(Vector3.Normalize(rayIn.Direction), record.Normal);
        scattered = new TracerRay(record.Point, reflected + _fuzz * RayMath.RandomInUnitSphere(), rayIn.Time);
        attenuation = _albedo;
        return Vector3.Dot(scattered.Direction, record.Normal) > 0f;
    }
}
```

- [ ] **Step 9: Create Dielectric.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Dielectric : Material
{
    private readonly float _ir;

    public Dielectric(float indexOfRefraction) => _ir = indexOfRefraction;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        attenuation = Color4.White;
        float ratio = record.FrontFace ? 1f / _ir : _ir;
        var unit = Vector3.Normalize(rayIn.Direction);
        float cos = MathF.Min(Vector3.Dot(-unit, record.Normal), 1f);
        float sin = MathF.Sqrt(1f - cos * cos);
        bool cannotRefract = ratio * sin > 1f;

        var dir = (cannotRefract || RayMath.Reflectance(cos, ratio) > RayMath.RandomFloat())
            ? RayMath.Reflect(unit, record.Normal)
            : RayMath.Refract(unit, record.Normal, ratio);

        scattered = new TracerRay(record.Point, dir, rayIn.Time);
        return true;
    }
}
```

- [ ] **Step 10: Create Emissive.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Materials;

public class Emissive : Material
{
    private readonly IProceduralTexture _emit;

    public Emissive(Color4 color) => _emit = new SolidColor(color);
    public Emissive(IProceduralTexture texture) => _emit = texture;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        attenuation = default;
        scattered = default;
        return false;
    }

    public override Color4 Emitted(float u, float v, Vector3 point) => _emit.Value(u, v, point);
}
```

- [ ] **Step 11: Create Isotropic.cs** (used by ConstantMedium)

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Materials;

public class Isotropic : Material
{
    private readonly IProceduralTexture _albedo;

    public Isotropic(Color4 color) => _albedo = new SolidColor(color);
    public Isotropic(IProceduralTexture texture) => _albedo = texture;

    public override bool Scatter(TracerRay rayIn, HitRecord record,
        out Color4 attenuation, out TracerRay scattered)
    {
        scattered = new TracerRay(record.Point, RayMath.RandomInUnitSphere(), rayIn.Time);
        attenuation = _albedo.Value(record.U, record.V, record.Point);
        return true;
    }
}
```

- [ ] **Step 12: Build**

```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 13: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): all material types and procedural textures"
```

---

### Task 5: Geometry

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/Sphere.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/MovingSphere.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/XYRect.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/XZRect.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/YZRect.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/Box.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/ConstantMedium.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/Translate.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Geometry/RotateY.cs`

- [ ] **Step 1: Create Sphere.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class Sphere : IHittable
{
    private readonly Vector3 _center;
    private readonly float _radius;
    private readonly Material _material;

    public Sphere(Vector3 center, float radius, Material material)
        { _center = center; _radius = radius; _material = material; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        var oc = ray.Position - _center;
        float a = ray.Direction.LengthSquared();
        float hb = Vector3.Dot(oc, ray.Direction);
        float c = oc.LengthSquared() - _radius * _radius;
        float disc = hb * hb - a * c;
        if (disc < 0f) return false;

        float sqd = MathF.Sqrt(disc);
        float root = (-hb - sqd) / a;
        if (root < tMin || root > tMax)
        {
            root = (-hb + sqd) / a;
            if (root < tMin || root > tMax) return false;
        }

        record = new HitRecord { T = root, Point = ray.At(root), Material = _material };
        var outNormal = (record.Point - _center) / _radius;
        record.SetFaceNormal(ray, outNormal);
        GetUV(outNormal, out record.U, out record.V);
        return true;
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        var r3 = new Vector3(_radius, _radius, _radius);
        box = new AABB(_center - r3, _center + r3);
        return true;
    }

    private static void GetUV(Vector3 p, out float u, out float v)
    {
        float theta = MathF.Acos(-p.Y);
        float phi = MathF.Atan2(-p.Z, p.X) + MathF.PI;
        u = phi / (2f * MathF.PI);
        v = theta / MathF.PI;
    }
}
```

- [ ] **Step 2: Create MovingSphere.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class MovingSphere : IHittable
{
    private readonly Vector3 _c0, _c1;
    private readonly float _t0, _t1, _radius;
    private readonly Material _material;

    public MovingSphere(Vector3 c0, Vector3 c1, float t0, float t1, float radius, Material material)
        { _c0 = c0; _c1 = c1; _t0 = t0; _t1 = t1; _radius = radius; _material = material; }

    public Vector3 Center(float time) => _c0 + ((time - _t0) / (_t1 - _t0)) * (_c1 - _c0);

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        var oc = ray.Position - Center(ray.Time);
        float a = ray.Direction.LengthSquared();
        float hb = Vector3.Dot(oc, ray.Direction);
        float c = oc.LengthSquared() - _radius * _radius;
        float disc = hb * hb - a * c;
        if (disc < 0f) return false;

        float sqd = MathF.Sqrt(disc);
        float root = (-hb - sqd) / a;
        if (root < tMin || root > tMax)
        {
            root = (-hb + sqd) / a;
            if (root < tMin || root > tMax) return false;
        }

        record = new HitRecord { T = root, Point = ray.At(root), Material = _material };
        record.SetFaceNormal(ray, (record.Point - Center(ray.Time)) / _radius);
        return true;
    }

    public bool BoundingBox(float time0, float time1, out AABB box)
    {
        var r3 = new Vector3(_radius, _radius, _radius);
        var b0 = new AABB(Center(time0) - r3, Center(time0) + r3);
        var b1 = new AABB(Center(time1) - r3, Center(time1) + r3);
        box = AABB.Surrounding(b0, b1);
        return true;
    }
}
```

- [ ] **Step 3: Create XYRect.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class XYRect : IHittable
{
    private readonly float _x0, _x1, _y0, _y1, _k;
    private readonly Material _mat;

    public XYRect(float x0, float x1, float y0, float y1, float k, Material mat)
        { _x0=x0; _x1=x1; _y0=y0; _y1=y1; _k=k; _mat=mat; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float t = (_k - ray.Position.Z) / ray.Direction.Z;
        if (t < tMin || t > tMax) return false;
        float x = ray.Position.X + t * ray.Direction.X;
        float y = ray.Position.Y + t * ray.Direction.Y;
        if (x < _x0 || x > _x1 || y < _y0 || y > _y1) return false;
        record = new HitRecord
        {
            T = t, Point = ray.At(t),
            U = (x-_x0)/(_x1-_x0), V = (y-_y0)/(_y1-_y0),
            Material = _mat
        };
        record.SetFaceNormal(ray, Vector3.UnitZ);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        box = new AABB(new Vector3(_x0, _y0, _k - 0.0001f), new Vector3(_x1, _y1, _k + 0.0001f));
        return true;
    }
}
```

- [ ] **Step 4: Create XZRect.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class XZRect : IHittable
{
    private readonly float _x0, _x1, _z0, _z1, _k;
    private readonly Material _mat;

    public XZRect(float x0, float x1, float z0, float z1, float k, Material mat)
        { _x0=x0; _x1=x1; _z0=z0; _z1=z1; _k=k; _mat=mat; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float t = (_k - ray.Position.Y) / ray.Direction.Y;
        if (t < tMin || t > tMax) return false;
        float x = ray.Position.X + t * ray.Direction.X;
        float z = ray.Position.Z + t * ray.Direction.Z;
        if (x < _x0 || x > _x1 || z < _z0 || z > _z1) return false;
        record = new HitRecord
        {
            T = t, Point = ray.At(t),
            U = (x-_x0)/(_x1-_x0), V = (z-_z0)/(_z1-_z0),
            Material = _mat
        };
        record.SetFaceNormal(ray, Vector3.UnitY);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        box = new AABB(new Vector3(_x0, _k - 0.0001f, _z0), new Vector3(_x1, _k + 0.0001f, _z1));
        return true;
    }
}
```

- [ ] **Step 5: Create YZRect.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class YZRect : IHittable
{
    private readonly float _y0, _y1, _z0, _z1, _k;
    private readonly Material _mat;

    public YZRect(float y0, float y1, float z0, float z1, float k, Material mat)
        { _y0=y0; _y1=y1; _z0=z0; _z1=z1; _k=k; _mat=mat; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        float t = (_k - ray.Position.X) / ray.Direction.X;
        if (t < tMin || t > tMax) return false;
        float y = ray.Position.Y + t * ray.Direction.Y;
        float z = ray.Position.Z + t * ray.Direction.Z;
        if (y < _y0 || y > _y1 || z < _z0 || z > _z1) return false;
        record = new HitRecord
        {
            T = t, Point = ray.At(t),
            U = (y-_y0)/(_y1-_y0), V = (z-_z0)/(_z1-_z0),
            Material = _mat
        };
        record.SetFaceNormal(ray, Vector3.UnitX);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        box = new AABB(new Vector3(_k - 0.0001f, _y0, _z0), new Vector3(_k + 0.0001f, _y1, _z1));
        return true;
    }
}
```

- [ ] **Step 6: Create Box.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class Box : IHittable
{
    private readonly Vector3 _min, _max;
    private readonly HittableList _sides = new();

    public Box(Vector3 min, Vector3 max, Material mat)
    {
        _min = min; _max = max;
        _sides.Add(new XYRect(min.X, max.X, min.Y, max.Y, max.Z, mat));
        _sides.Add(new XYRect(min.X, max.X, min.Y, max.Y, min.Z, mat));
        _sides.Add(new XZRect(min.X, max.X, min.Z, max.Z, max.Y, mat));
        _sides.Add(new XZRect(min.X, max.X, min.Z, max.Z, min.Y, mat));
        _sides.Add(new YZRect(min.Y, max.Y, min.Z, max.Z, max.X, mat));
        _sides.Add(new YZRect(min.Y, max.Y, min.Z, max.Z, min.X, mat));
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
        => _sides.Hit(ray, tMin, tMax, out record);

    public bool BoundingBox(float t0, float t1, out AABB box)
        { box = new AABB(_min, _max); return true; }
}
```

- [ ] **Step 7: Create ConstantMedium.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Geometry;

public class ConstantMedium : IHittable
{
    private readonly IHittable _boundary;
    private readonly float _negInvDensity;
    private readonly Material _phase;

    public ConstantMedium(IHittable boundary, float density, Color4 color)
        { _boundary = boundary; _negInvDensity = -1f / density; _phase = new Isotropic(color); }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        record = null;
        if (!_boundary.Hit(ray, float.MinValue, float.MaxValue, out var r1)) return false;
        if (!_boundary.Hit(ray, r1!.T + 0.0001f, float.MaxValue, out var r2)) return false;

        r1.T = Math.Max(r1.T, tMin);
        r2!.T = Math.Min(r2.T, tMax);
        if (r1.T >= r2.T) return false;
        r1.T = Math.Max(r1.T, 0f);

        float len = ray.Direction.Length();
        float inside = (r2.T - r1.T) * len;
        float dist = _negInvDensity * MathF.Log(RayMath.RandomFloat());
        if (dist > inside) return false;

        float t = r1.T + dist / len;
        record = new HitRecord { T = t, Point = ray.At(t), Normal = Vector3.UnitX, FrontFace = true, Material = _phase };
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
        => _boundary.BoundingBox(t0, t1, out box);
}
```

- [ ] **Step 8: Create Translate.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Geometry;

public class Translate : IHittable
{
    private readonly IHittable _obj;
    private readonly Vector3 _offset;

    public Translate(IHittable obj, Vector3 offset) { _obj = obj; _offset = offset; }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        var moved = new TracerRay(ray.Position - _offset, ray.Direction, ray.Time);
        if (!_obj.Hit(moved, tMin, tMax, out record)) return false;
        record!.Point += _offset;
        record.SetFaceNormal(moved, record.Normal);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box)
    {
        if (!_obj.BoundingBox(t0, t1, out box)) return false;
        box = new AABB(box.Min + _offset, box.Max + _offset);
        return true;
    }
}
```

- [ ] **Step 9: Create RotateY.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Geometry;

public class RotateY : IHittable
{
    private readonly IHittable _obj;
    private readonly float _sin, _cos;
    private readonly bool _hasBox;
    private readonly AABB _bbox;

    public RotateY(IHittable obj, float angleDeg)
    {
        _obj = obj;
        float rad = angleDeg * MathF.PI / 180f;
        _sin = MathF.Sin(rad);
        _cos = MathF.Cos(rad);
        _hasBox = obj.BoundingBox(0f, 1f, out var b);

        var mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        for (int i = 0; i < 2; i++)
        for (int j = 0; j < 2; j++)
        for (int k = 0; k < 2; k++)
        {
            float x = i*b.Max.X + (1-i)*b.Min.X;
            float y = j*b.Max.Y + (1-j)*b.Min.Y;
            float z = k*b.Max.Z + (1-k)*b.Min.Z;
            float nx = _cos*x + _sin*z;
            float nz = -_sin*x + _cos*z;
            mn = new Vector3(Math.Min(mn.X, nx), Math.Min(mn.Y, y), Math.Min(mn.Z, nz));
            mx = new Vector3(Math.Max(mx.X, nx), Math.Max(mx.Y, y), Math.Max(mx.Z, nz));
        }
        _bbox = new AABB(mn, mx);
    }

    public bool Hit(TracerRay ray, float tMin, float tMax, out HitRecord? record)
    {
        var o = new Vector3(_cos*ray.Position.X - _sin*ray.Position.Z, ray.Position.Y, _sin*ray.Position.X + _cos*ray.Position.Z);
        var d = new Vector3(_cos*ray.Direction.X - _sin*ray.Direction.Z, ray.Direction.Y, _sin*ray.Direction.X + _cos*ray.Direction.Z);
        var rot = new TracerRay(o, d, ray.Time);

        if (!_obj.Hit(rot, tMin, tMax, out record)) return false;

        var p  = new Vector3( _cos*record!.Point.X  + _sin*record.Point.Z,  record.Point.Y,  -_sin*record.Point.X  + _cos*record.Point.Z);
        var n  = new Vector3( _cos*record.Normal.X  + _sin*record.Normal.Z, record.Normal.Y, -_sin*record.Normal.X  + _cos*record.Normal.Z);
        record.Point = p;
        record.SetFaceNormal(rot, n);
        return true;
    }

    public bool BoundingBox(float t0, float t1, out AABB box) { box = _bbox; return _hasBox; }
}
```

- [ ] **Step 10: Build**

```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 11: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): all geometry primitives"
```

---

### Task 6: Camera and Scenes

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Camera/TracerCamera.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Scenes/World.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Scenes/CornellBox.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Scenes/TwoSpheres.cs`

- [ ] **Step 1: Create TracerCamera.cs**

```csharp
using System;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;

namespace Fluint.Graphics.RayTracer.Camera;

public class TracerCamera
{
    private readonly Vector3 _origin;
    private readonly Vector3 _llCorner;
    private readonly Vector3 _horizontal;
    private readonly Vector3 _vertical;
    private readonly Vector3 _u, _v;
    private readonly float _lensRadius;
    private readonly float _t0, _t1;

    public TracerCamera(
        Vector3 lookFrom, Vector3 lookAt, Vector3 vUp,
        float vFovDeg, float aspectRatio,
        float aperture = 0f, float focusDist = 1f,
        float time0 = 0f, float time1 = 0f)
    {
        float theta = vFovDeg * MathF.PI / 180f;
        float h = MathF.Tan(theta / 2f);
        float vpH = 2f * h;
        float vpW = aspectRatio * vpH;

        var w = Vector3.Normalize(lookFrom - lookAt);
        _u = Vector3.Normalize(Vector3.Cross(vUp, w));
        _v = Vector3.Cross(w, _u);

        _origin     = lookFrom;
        _horizontal = focusDist * vpW * _u;
        _vertical   = focusDist * vpH * _v;
        _llCorner   = _origin - _horizontal / 2f - _vertical / 2f - focusDist * w;
        _lensRadius = aperture / 2f;
        _t0 = time0; _t1 = time1;
    }

    public TracerRay GetRay(float s, float t)
    {
        var rd = _lensRadius * RayMath.RandomInUnitDisk();
        var offset = _u * rd.X + _v * rd.Y;
        float time = _t0 + RayMath.RandomFloat() * (_t1 - _t0);
        return new TracerRay(
            _origin + offset,
            _llCorner + s * _horizontal + t * _vertical - _origin - offset,
            time);
    }
}
```

- [ ] **Step 2: Create World.cs**

```csharp
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;

namespace Fluint.Graphics.RayTracer.Scenes;

public abstract class World : HittableList
{
    public TracerCamera Camera { get; protected set; } = null!;

    public abstract void Start();
    public virtual void Update(float deltaTime) { }
}
```

- [ ] **Step 3: Create CornellBox.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Geometry;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Scenes;

public class CornellBox : World
{
    public override void Start()
    {
        var red   = new Lambertian(new Color4(0.65f, 0.05f, 0.05f, 1f));
        var white = new Lambertian(new Color4(0.73f, 0.73f, 0.73f, 1f));
        var green = new Lambertian(new Color4(0.12f, 0.45f, 0.15f, 1f));
        var light = new Emissive(new Color4(15f, 15f, 15f, 1f));

        Add(new YZRect(  0f, 555f,   0f, 555f, 555f, green));
        Add(new YZRect(  0f, 555f,   0f, 555f,   0f, red));
        Add(new XZRect(213f, 343f, 227f, 332f, 554f, light));
        Add(new XZRect(  0f, 555f,   0f, 555f,   0f, white));
        Add(new XZRect(  0f, 555f,   0f, 555f, 555f, white));
        Add(new XYRect(  0f, 555f,   0f, 555f, 555f, white));

        IHittable b1 = new Box(Vector3.Zero, new Vector3(165f, 330f, 165f), white);
        b1 = new RotateY(b1, 15f);
        b1 = new Translate(b1, new Vector3(265f, 0f, 295f));
        Add(b1);

        IHittable b2 = new Box(Vector3.Zero, new Vector3(165f, 165f, 165f), white);
        b2 = new RotateY(b2, -18f);
        b2 = new Translate(b2, new Vector3(130f, 0f, 65f));
        Add(b2);

        Camera = new TracerCamera(
            lookFrom:    new Vector3(278f, 278f, -800f),
            lookAt:      new Vector3(278f, 278f, 0f),
            vUp:         Vector3.Up,
            vFovDeg:     40f,
            aspectRatio: 1f);
    }
}
```

- [ ] **Step 4: Create TwoSpheres.cs**

```csharp
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Camera;
using Fluint.Graphics.RayTracer.Geometry;
using Fluint.Graphics.RayTracer.Materials;

namespace Fluint.Graphics.RayTracer.Scenes;

public class TwoSpheres : World
{
    public override void Start()
    {
        var checker = new CheckerTexture(
            new Color4(0.2f, 0.3f, 0.1f, 1f),
            new Color4(0.9f, 0.9f, 0.9f, 1f));

        Add(new Sphere(new Vector3(0f, -10f, 0f), 10f, new Lambertian(checker)));
        Add(new Sphere(new Vector3(0f,  10f, 0f), 10f, new Lambertian(checker)));

        Camera = new TracerCamera(
            lookFrom:    new Vector3(13f, 2f, 3f),
            lookAt:      Vector3.Zero,
            vUp:         Vector3.Up,
            vFovDeg:     20f,
            aspectRatio: 1f);
    }
}
```

- [ ] **Step 5: Build**

```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 6: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): TracerCamera + CornellBox + TwoSpheres scenes"
```

---

### Task 7: Renderer

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Rendering/RayTracerRenderer.cs`

- [ ] **Step 1: Create RayTracerRenderer.cs**

```csharp
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Mathematics;
using Fluint.Graphics.RayTracer.Core;
using Fluint.Graphics.RayTracer.Helpers;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Rendering;

public class RayTracerRenderer
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _spp;
    private readonly int _maxDepth;

    private Thread? _thread;
    private volatile bool _running;
    private byte[]? _readyBuffer;

    public RayTracerRenderer(int width, int height, int samplesPerPixel, int maxDepth)
    {
        _width = width; _height = height; _spp = samplesPerPixel; _maxDepth = maxDepth;
    }

    public byte[]? ConsumeBuffer() => Interlocked.Exchange(ref _readyBuffer, null);

    public void Start(World world)
    {
        _running = true;
        _thread = new Thread(() => Loop(world)) { IsBackground = true, Name = "RayTracer" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(3000);
    }

    private void Loop(World world)
    {
        world.Start();

        while (_running)
        {
            var pixels = new Color4[_width * _height];
            var tiles = BuildTiles(16);

            Parallel.ForEach(tiles, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
                tile =>
                {
                    int ex = Math.Min(tile.x + tile.w, _width);
                    int ey = Math.Min(tile.y + tile.h, _height);
                    for (int y = tile.y; y < ey; y++)
                    for (int x = tile.x; x < ex; x++)
                    {
                        var acc = new Color4(0f);
                        for (int s = 0; s < _spp; s++)
                        {
                            float u = (x + RayMath.RandomFloat()) / (_width  - 1);
                            float v = (y + RayMath.RandomFloat()) / (_height - 1);
                            var ray   = world.Camera.GetRay(u, v);
                            var color = Trace(ray, world, _maxDepth);
                            acc.Red   += color.Red;
                            acc.Green += color.Green;
                            acc.Blue  += color.Blue;
                        }
                        acc.Red   /= _spp;
                        acc.Green /= _spp;
                        acc.Blue  /= _spp;
                        acc.Alpha  = 1f;
                        // flip Y: ray tracer origin is bottom-left, texture origin is top-left
                        pixels[(_height - 1 - y) * _width + x] = acc;
                    }
                });

            var buf = ToRgba8(pixels);
            Interlocked.Exchange(ref _readyBuffer, buf);
        }
    }

    private static Color4 Trace(TracerRay ray, IHittable world, int depth)
    {
        if (depth <= 0) return Color4.Black;

        if (!world.Hit(ray, 0.001f, float.MaxValue, out var rec))
            return Color4.Black; // black background (Cornell box lights itself)

        var emitted = rec!.Material!.Emitted(rec.U, rec.V, rec.Point);

        if (!rec.Material.Scatter(ray, rec, out var atten, out var scattered))
            return emitted;

        var bounced = Trace(scattered, world, depth - 1);
        return new Color4(
            emitted.Red   + atten.Red   * bounced.Red,
            emitted.Green + atten.Green * bounced.Green,
            emitted.Blue  + atten.Blue  * bounced.Blue,
            1f);
    }

    private byte[] ToRgba8(Color4[] pixels)
    {
        var buf = new byte[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            buf[i*4+0] = RayMath.GammaToByte(pixels[i].Red);
            buf[i*4+1] = RayMath.GammaToByte(pixels[i].Green);
            buf[i*4+2] = RayMath.GammaToByte(pixels[i].Blue);
            buf[i*4+3] = 255;
        }
        return buf;
    }

    private List<(int x, int y, int w, int h)> BuildTiles(int size)
    {
        var tiles = new List<(int, int, int, int)>();
        for (int y = 0; y < _height; y += size)
        for (int x = 0; x < _width;  x += size)
            tiles.Add((x, y, size, size));
        return tiles;
    }
}
```

- [ ] **Step 2: Build**

```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 3: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): tile-based path tracing renderer with background thread"
```

---

### Task 8: Fluint Integration — IRayTracerPanel, RayTracerPanel, RayTracerJob

**Files:**
- Create: `experimental/Fluint.Graphics.RayTracer/Integration/IRayTracerPanel.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Integration/RayTracerPanel.cs`
- Create: `experimental/Fluint.Graphics.RayTracer/Integration/RayTracerJob.cs`

- [ ] **Step 1: Create IRayTracerPanel.cs**

```csharp
using Fluint.Layer;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.UI;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Integration;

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

- [ ] **Step 2: Create RayTracerPanel.cs**

```csharp
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Graphics.RayTracer.Rendering;
using Fluint.Graphics.RayTracer.Scenes;

namespace Fluint.Graphics.RayTracer.Integration;

public class RayTracerPanel : IRayTracerPanel
{
    private readonly ModulePacket _packet;
    private ITexture? _texture;
    private RayTracerRenderer? _renderer;

    public RayTracerPanel(ModulePacket packet)
    {
        _packet = packet;
        Width = 512;
        Height = 512;
        SamplesPerPixel = 4;
        MaxDepth = 8;
        Scene = new CornellBox();
    }

    public int Width { get; set; }
    public int Height { get; set; }
    public int SamplesPerPixel { get; set; }
    public int MaxDepth { get; set; }
    public World Scene { get; set; }

    public void Initialize(IUILayer layer, IGraphicsFactory factory)
    {
        var texFactory = factory.CreateTextureFactory();
        _texture = texFactory.CreateTexture(Width, Height);

        var texView = _packet.CreateScoped<ITextureView>();
        texView.Size = new Vector2i(Width, Height);
        texView.Texture = _texture;
        texView.Begin("ray_tracer_image");

        var container = _packet.CreateScoped<IContainer>();
        container.Title = "Ray Tracer";
        container.Resizable = false;
        container.ScrollBar = false;
        container["ray_tracer_image"] = texView;
        layer.Controls["ray_tracer"] = container;
        container.Begin("ray_tracer");

        _renderer = new RayTracerRenderer(Width, Height, SamplesPerPixel, MaxDepth);
        _renderer.Start(Scene);
    }

    public void Tick()
    {
        var buf = _renderer?.ConsumeBuffer();
        if (buf != null)
            _texture!.SetData(buf);
    }
}
```

- [ ] **Step 3: Create RayTracerJob.cs**

```csharp
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Jobs;
using Fluint.Layer.Windowing;

namespace Fluint.Graphics.RayTracer.Integration;

public class RayTracerJob : IJob
{
    private readonly ModulePacket _packet;
    private IRayTracerPanel? _panel;

    public RayTracerJob(ModulePacket packet) => _packet = packet;

    public JobSchedule Schedule => JobSchedule.WindowRender;
    public int Priority => 50;

    public void Start(JobArgs args)
    {
        if (_panel == null)
        {
            var window = (IWindow)args.Invoker;
            _panel = _packet.CreateScoped<IRayTracerPanel>();
            _panel.Initialize(window.UILayer, _packet.CreateScoped<IGraphicsFactory>());
        }
        _panel.Tick();
    }
}
```

- [ ] **Step 4: Build**

```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected: Build succeeded with 0 errors.

- [ ] **Step 5: Commit**

```bash
git add experimental/Fluint.Graphics.RayTracer/
git commit -m "feat(raytracer): Fluint integration — IRayTracerPanel, RayTracerPanel, RayTracerJob"
```

---

### Task 9: Solution wiring and final build

**Files:**
- Modify: `Fluint.sln` — add `Fluint.Graphics.RayTracer` project

- [ ] **Step 1: Add project to solution**

```bash
cd /Users/yaman/Developer/Fluint
dotnet sln add experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj
```

Expected output:
```
Project `experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj` added to the solution.
```

- [ ] **Step 2: Full solution build**

```bash
dotnet build Fluint.sln
```

Expected: Build succeeded. If `Fluint.Graphics.RayTracer` fails but other projects succeed, fix errors in the ray tracer project before proceeding.

- [ ] **Step 3: Verify module is discoverable**

The `RayTracerJob` class implements `IJob` (Instanced) and `RayTracerPanel` implements `IRayTracerPanel` (Scoped). The build configuration `Release With Modules Setup` copies the DLL to `output/release/<platform>/base/` where Fluint picks it up automatically.

Build with the modules configuration:
```bash
dotnet build experimental/Fluint.Graphics.RayTracer/Fluint.Graphics.RayTracer.csproj -c "Debug With Modules Setup"
```

Expected: DLL appears in the output/debug folder alongside other module DLLs.

- [ ] **Step 4: Final commit**

```bash
git add Fluint.sln
git commit -m "feat(raytracer): add Fluint.Graphics.RayTracer to solution"
```

---

## Self-Review Checklist

**Spec coverage:**
- [x] Background thread rendering → `RayTracerRenderer` bg Thread + Parallel.ForEach tiles
- [x] Renders to ITexture → `SetData<byte>()` in `RayTracerPanel.Tick()`
- [x] Editor window → `IContainer` + `ITextureView` registered in `layer.Controls`
- [x] No platform-dependent libs → only `Fluint.Layer`, BCL
- [x] Fluint math (Vector3, Color4) → used throughout, no OpenTK
- [x] Fluint patterns for interfaces → `IRayTracerPanel` with `[Module][Initialization(Scoped)]`
- [x] All geometry from reference → Sphere, MovingSphere, Box, 3 rects, ConstantMedium, Translate, RotateY
- [x] All materials from reference → Lambertian, Metal, Dielectric, Emissive, Isotropic
- [x] Textures → SolidColor, Checker, Perlin/Noise (ImageTexture dropped per spec — no platform image loader)
- [x] Camera with DoF + motion blur → `TracerCamera`
- [x] BVH acceleration → `BVHNode`
- [x] Two bundled scenes → CornellBox (default), TwoSpheres
- [x] Solution wiring → Task 9

**Type consistency:**
- `TracerRay` used everywhere for the path tracer ray (not `Fluint.Layer.Mathematics.Ray`)
- `IProceduralTexture.Value(u,v,point)` matches calls in Lambertian, Emissive, Isotropic, NoiseTexture, CheckerTexture
- `RayMath.GammaToByte(float)` matches use in `RayTracerRenderer.ToRgba8`
- `HitRecord.SetFaceNormal(TracerRay, Vector3)` called consistently across all geometry
- `IContainer` used as `IDictionary<string, IGuiComponent>` — children added via `container["key"] = value`
