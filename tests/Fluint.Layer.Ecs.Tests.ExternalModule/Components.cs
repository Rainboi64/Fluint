using Fluint.Layer.Ecs;

namespace Fluint.Layer.Ecs.Tests.ExternalModule;

/// <summary>A named component that only this assembly knows as a C# type.</summary>
[Component("external.health")]
public struct Health
{
    public int Current;
    public int Maximum;
}

/// <summary>A named component with a managed reference.</summary>
[Component("external.label")]
public struct Label
{
    public string Text;
}

/// <summary>No attribute: runtime-only, must not be picked up by RegisterAssembly.</summary>
public struct Unnamed
{
    public int Value;
}

/// <summary>The attribute is only read on structs; this class must be ignored.</summary>
public sealed class NotAComponent
{
    public int Value;
}
