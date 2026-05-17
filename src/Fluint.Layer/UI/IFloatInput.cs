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
