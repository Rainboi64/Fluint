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

    public string Name { get; private set; } = string.Empty;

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
        Name = name;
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
