# Panels

A panel is a module that says **what** it shows. Fluint draws it, in the colours and sizes of the theme. Because Fluint
knows every control, an AI agent can read a panel, change a value and press a button without the author doing anything for it.

Panels are not on the screen yet: the map editor still draws its own, and will change to these with docking. Everything
else on this page works.

## An example

```csharp
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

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
```

Put it into a module (`module-create My.Panels`, see [Replacing modules while Fluint runs](module-hot-swap.md)) and
`module-update` it. It appears in `panels` at once, and disappears when the module is removed.

## What an agent sees

`panel-read sample.lights`:

```json
{"panel":"sample.lights","title":"Lights","controls":[
{"kind":"text","text":"3 lights"},
{"kind":"row","id":"light.Ceiling","label":"Ceiling","enabled":true},
{"kind":"row","id":"light.Desk","label":"Desk","selected":true,"enabled":true},
{"kind":"row","id":"light.Window","label":"Window","enabled":true},
{"kind":"heading","text":"Desk"},
{"kind":"checkbox","id":"on","label":"On","value":true,"enabled":true},
{"kind":"slider","id":"brightness","label":"Brightness","value":4,"min":0,"max":10,"enabled":true},
{"kind":"number","id":"steps","label":"Steps","value":8,"min":1,"max":50,"whole_number":true,"enabled":true},
{"kind":"choice","id":"shadows","label":"Shadows","value":"soft","choices":["none","hard","soft"],"enabled":true},
{"kind":"button","id":"add","label":"Add","enabled":true},
{"kind":"button","id":"export","label":"Export","enabled":true,"person_only":true}]}
```

| Command | Access | |
|---|---|---|
| `panels` | Read | every panel, and the problem of one that failed |
| `panel-read <panel> [find] [skip]` | Read | what it shows now, at most 100 things at once |
| `panel-set <panel> <control> <value>` | Write | a new value, within the same limits as for a person |
| `panel-press <panel> <control> [action]` | Write | presses a button or clicks a row |

These commands draw the panel once into a list instead of onto the screen, so they work the same for a panel that is not
visible, and never disturb what a person is typing. An agent's value goes to its control in the middle of that, where a
person's would arrive: `ui.Slider` returns true and the panel does what it always does. The screen shows it on the next frame.

## Rules

1. **Every control has an id that is unique in its panel.** Two with the same id are an error. The id belongs to what is
   changed: a name field of the selected object is `$"name.{id}"`, not `"name"`. Otherwise an agent that has read one object
   could rename the next one.
2. **Change something only when a control returns that it was used.** `Draw` runs on every frame, and once more when an
   agent reads or uses the panel, also when it is not on the screen. Do not count frames in it.
3. **Put `ui.PersonOnly()` around everything that is for a person only**: a question for consent, and whatever reaches beyond the
   editor (files, the network, modules, ending the program). Include every field the answer depends on. An agent
   sees these controls and is refused when it uses them.
4. **Run commands through `ICommandRunner`, without a context.** When a person clicked they run for that person. When an agent
   pressed they are checked for the agent, so a Dangerous command is refused even if you forgot rule 3. Do it at once
   and not later from a timer or on the next frame: then nobody knows any more who asked.
5. **Text goes through `ILocalizationManager.Fetch(name, english)`.** Without a label the id is shown as words, and is
   translated under `panel id.control id`, for example `sample.lights.brightness`.
6. **Colours come from `ThemeColor`.** `CanvasColor.FromData` is only for a colour that is itself the content.

`Number`, `TextField` and `Choice` return true once, when the person is done, so one entry can be one undo step. `Slider` returns
true on every frame while it is moved.

A **canvas** is a free area for a graph or a colour wheel. An agent sees only its description, so put what can be changed there
into a control beside it as well.

## When a panel fails

The error is shown in its place with a button to try again, and is written to the log once. The other panels carry on. An agent
sees the same text and button (`panel-press my.panel retry`). A new version of the module starts without the problem.

## Showing a panel

`IPanelHost.Draw("sample.lights")` draws a panel into the ImGui window that is open. `IPanelUi` does not know about panels,
so anything else that describes settings can use the same controls.
