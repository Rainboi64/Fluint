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
