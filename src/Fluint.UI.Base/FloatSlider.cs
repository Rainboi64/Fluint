using System;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

public class FloatSlider : IFloatSlider
{
    public string Name { get; private set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
    public float Value { get; set; }
    public float Min { get; set; }
    public float Max { get; set; } = 1f;
    public Action<float> OnChanged { get; set; }

    public void Begin(string name) => Name = name;

    public void Tick()
    {
        var v = Value;
        if (ImGui.SliderFloat($"{Label}###{Name}", ref v, Min, Max))
        {
            Value = v;
            OnChanged?.Invoke(v);
        }
    }
}
