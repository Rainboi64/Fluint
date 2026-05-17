using System;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

public class FloatInput : IFloatInput
{
    public string Name { get; private set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
    public float Value { get; set; }
    public float Step { get; set; } = 0.1f;
    public Action<float> OnChanged { get; set; }

    public void Begin(string name) => Name = name;

    public void Tick()
    {
        var v = Value;
        if (ImGui.InputFloat($"{Label}###{Name}", ref v, Step))
        {
            Value = v;
            OnChanged?.Invoke(v);
        }
    }
}
