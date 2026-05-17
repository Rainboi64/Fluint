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
