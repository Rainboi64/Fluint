#nullable enable

using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>The example of docs/articles/panels.md. A test checks that the two are the same.</summary>
public sealed class LightsPanel(ILocalizationManager language) : IEditorPanel
{
    private static readonly string[] Shadows = ["none", "hard", "soft"];

    private readonly List<string> _lights = ["Ceiling", "Desk", "Window"];
    private float _brightness = 4;
    private bool _isOn = true;
    private string _selected = "Desk";
    private string _shadows = "soft";
    private int _steps = 8;

    public string Id => "sample.lights";

    public string Title => language.Fetch("sample.lights.title", "Lights");

    public void Draw(IPanelUi ui)
    {
        ui.Text($"{_lights.Count} lights", ThemeColor.Muted);
        foreach (var light in _lights)
        {
            if (ui.Row($"light.{light}", light, selected: light == _selected) == RowAction.Select)
            {
                _selected = light;
            }
        }

        ui.Heading(_selected);
        ui.Checkbox("on", ref _isOn);
        using (ui.Disabled(!_isOn))
        {
            ui.Slider("brightness", ref _brightness, 0, 10);
            ui.Number("steps", ref _steps, 1, 50);
            ui.Choice("shadows", ref _shadows, Shadows);
        }

        using (ui.Columns(2))
        {
            if (ui.Button("add", language.Fetch("sample.lights.add", "Add")))
            {
                _lights.Add($"Light {_lights.Count + 1}");
            }

            // Writes a file, so it is not for agents.
            using (ui.PersonOnly())
            {
                ui.Button("export", language.Fetch("sample.lights.export", "Export"));
            }
        }
    }
}
