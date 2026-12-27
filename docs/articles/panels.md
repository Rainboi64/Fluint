# Panels

A panel is a module that says **what** it shows. Fluint draws it, in the colours and sizes of the theme. Because Fluint
knows every control, an AI agent can read a panel, change a value and press a button without the author doing anything for it.

The map editor consists of them: Objects, Details, [Files](project-files.md#the-files-panel), and the [views](views.md). They can be dragged beside each
other, behind each other's tabs or out into a window of their own, by a person and by an agent.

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
`module-update` it. It appears in `panels` and in the menu View > Panels at once. It is not opened by itself, because the
screen belongs to the person. When the module is replaced the panel stays where it is, and when the module is removed its
place stays and says so, until the module is back or the person closes it.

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
| `panel-press <panel> <control> [action]` | Write | presses a button, clicks a row or chooses a menu item |
| `panel-drop <panel> <control> <to-control> [to-panel] [x] [y]` | Write | drags what one control offers to another one |
| `panel-wheel <panel>` | Read | what the [wheel](wheel.md) offers the person there now, and the letters for it |
| `panel-keys <panel>` | Read | what every key does there now, as the [picture of the keyboard](key-map.md) shows it |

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

`TextField` and `Choice` return true once, when the person is done, so one entry can be one undo step. `Slider`, a `Color` in
its picker, and a `Number` or `Vector` while its label is dragged, return true on every change. `ui.IsContinuing` then says whether it is still the
same drag. This is how a whole drag becomes one undo step of a level:

```csharp
if (ui.Vector("position", ref position, unit: "m"))
{
    // The first change is a step of its own, and every further one takes its place.
    var result = ui.IsContinuing ? editor.Amend(session, Move(position)) : editor.ExecuteJson(session, Move(position));
}
```

Everything is calculated from where the drag began, because `Amend` goes back to that first. `DetailsPanel` in
`src/Fluint.Editor.Map` also handles a drag that ends where it began, which leaves no step.

### Numbers

Every field for a number does maths: `2.5+0.25`, `(3-0.4)/2`, or `*2` and `+1` to go on from what was there. An agent can write the same.

`ui.Numbers` shows a few that belong together, each with a letter, and also when they belong to several things. A `null` is
a number that is not the same for all of them and shows as a dash. The answer is not a value but a change, so that `+1` can be done to each:

```csharp
if (ui.Numbers($"position.{key}", [new("x", "X", common.X), new("y", "Y", common.Y), new("z", "Z", common.Z)], "Place") is var (number, change))
{
    foreach (var item in items)
    {
        Move(item, number, change.Of(item.Position[number]));
    }
}
```

`using (ui.On(center, width))` puts the next control onto the canvas before it, for the sizes in a drawing. For an agent it is
a control like every other.

`ui.Color("accent", ref color)` is a colour, 0xRRGGBB: a square that opens a picker, and a field for `#RRGGBB`, which is also how an
agent reads and sets it. `ThemePanel` in the same folder uses it with `ITheme.Set(..., amend: ui.IsContinuing)`.

`ui.Compose("message", ref text)` is a field for messages: true when Enter was pressed, while `text` always has what is written so
far. `ui.Secret("key", out var value)` is a field for a key. It shows dots, gives the value once, and no agent can see or set it.
`ui.Scroll("messages", content, below)` scrolls content of any height and keeps what is below in sight, and `using (ui.Card())`
puts a thin line around what belongs together. The [chat](chat.md) uses all four.

## Lists, pictures and drawings

```csharp
ui.List("objects", items.Count, i =>
{
    var item = items[i];
    var eye = new RowButton(Icons.Eye, item.IsHidden ? "Show" : "Hide", item.IsHidden);
    switch (ui.Row($"object.{item.Id}", item.Name, look: new RowLook(Icons.Block, IsFaded: item.IsHidden, Button: eye)))
    {
        case RowAction.Select: clicked = item; break;
        case RowAction.Button: item.IsHidden = !item.IsHidden; break;
    }
});

ui.Pictures("shape", ref shape, [new PanelPicture("box", "Box", Icons.Box), new PanelPicture("arch", "Arch", Icons.Arch)]);
```

A **list** scrolls by itself and only draws the rows that can be seen, so thousands are fine. An agent still gets them all, and
presses the button of a row with `panel-press <panel> <row> button`. **Pictures** are a choice that is easier to see than to read; an
agent sees an ordinary choice. A `PanelIcon` is a few lines in a square, so it takes the colours of the theme.
With `open: true` the words of a **choice** stand beside each other instead of in a list that opens; for a few short ones.

`RowLook.Swatch` is a small square of colour at the end of a row, for what a thing is made of.

A **menu** opens where the mouse is. `ui.Row` returns `RowAction.Menu` for a right click:

```csharp
if (ui.Menu("menu", open: clicked == RowAction.Menu, () => [new("rename", "Rename"), new("delete", "Delete", "Del", StartsGroup: true)]) is { } chosen)
{
    Do(chosen);
}
```

An agent does not have to open it. It sees each item as a control (`menu.delete`) and presses that. Use `IsPersonOnly` for an item
that rule 3 is about.

A **canvas** is a free area for a graph, a colour wheel or an image from the graphics card (`ICanvas.Image`). `IMapPainter`, which
the tools of the map editor draw with, is a canvas that also knows lines in 3D. An agent sees only its description, so put what can
be changed there into a control beside it as well.

`ICanvas.Input` has everything a person does on a canvas: all mouse buttons, the wheel, two fingers, and the keyboard once they have
clicked into it. Until they click somewhere else, keys mean nothing in the rest of the editor (`IPanelHost.Keyboard`). A canvas that
never asks for it leaves the keyboard alone.

`ui.Side` puts a canvas and the controls that belong to it side by side, or one below the other in a narrow panel. A long menu gets a
field to search in with `ui.Menu(..., search: "Find a box")`. `ui.Value(id, info, ref json)` shows the control that suits a value
described with [`[Value]`](materials.md).

With `tile: 96` the same rows of a list stand side by side as **tiles**, with a large picture (`RowLook.Picture`, a `RowLook.Drawing` on a small canvas, the `Swatch` as a whole surface, or the icon) and the name
below it. `using (ui.Line())` puts buttons, texts and fields side by side, each as wide as it needs, and goes on in the next line.

## Boxes and wires

`ui.Nodes` is a whole [node editor](node-editor.md): boxes, pins, wires, comments, values typed on a pin.

## Showing in the Details what is selected

There is one Details panel for everything. A panel in which something can be selected has none of its own. Its module brings an `ISelectionDetails`:

```csharp
public sealed class LampDetails(LevelWorkspace workspace, Lamps lamps) : ISelectionDetails
{
    public string Source => "lamps";

    public bool HasSomething => lamps.Selected != null;

    public void Draw(IPanelUi ui) { ... }
}
```

and whenever the person selects something in the panel, it calls `workspace.Selection.Show("lamps")`. The Details show that until something is selected somewhere else, or a tool is taken. The objects of the level use the same, with `SelectionDesk.Level`.

## Dragging something to another control

A row or a button can offer something, and a row, button, list or canvas can take it, also in another panel:

```csharp
// Where it comes from.
ui.Row($"file.{file.Path}", file.Name);
ui.Offer(new PanelDrag(PanelDrag.File, file.Path, file.Name));

// Where it goes.
ui.Row($"folder.{folder}", folder);
if (ui.Accept(drop => drop.Item.Kind != PanelDrag.File ? null
        : IsIn(folder, drop.Item.Value) ? new DropAnswer("It is there already", IsRefused: true)
        : new DropAnswer($"Move to {folder}")) is { } dropped)
{
    Move(dropped.Item.Value, folder);
}
```

The question is asked on every frame while something is held over the control. `null` means "not for me", and then what is around
the control is asked: a row before its list. The answer is what the person reads at the mouse, and why it was refused is what an
agent gets. It is also the moment to show what would happen: a view places the prefab for the time being. Fluint draws what is at the
mouse, a press that became a drag is no click any more, and Esc puts it back.

An agent sees `"offers":"file textures/brick.png"` and `"takes_drops":true`, and uses `panel-drop`. `PanelDrop.Position` is null when
it gave no place.

### Files that can be placed in a level

The views take files. What can be done with one is up to the modules: `IFilePlacer` in `Fluint.Layer.Levels` says which files it
is for and which operation of the level places one.

```csharp
public sealed class PrefabPlacer : IFilePlacer
{
    public bool CanPlace(string path) => LevelFiles.IsPrefab(path);

    public JsonObject Place(string path, Vector3 position)
    {
        return new JsonObject { ["op"] = "place_copy", ["prefab"] = path, ["position"] = new JsonArray(position.X, position.Y, position.Z) };
    }
}
```

This one is there, so a prefab can be dragged from the Files panel into a view: it follows the mouse on the grid, or freely with Cmd or
Ctrl, and is one undo step. Nothing places images yet, and a view says so. `file-place <file> <x> <y> <z>` does the same as a command.

### Files that a panel opens

A double click in the Files panel asks every `IFileOpener` whether it is for that file. `IPanelLayout.OpenBeside(panel, view, by)` then
shows a panel in the place of all views but one, and closing it brings them back. A panel that the person has put somewhere else opens there.

## Every place can show anything

A panel that is alone in its place has no tab and no frame. While the mouse is near its top, a short line is there: dragging it moves
the panel, and a click opens the menu of the place. Panels that share a place have tabs, which do the same.

That menu is one for everything: what a view can show, its look, **Another panel**, **Fill the space of the views**, **Split right**,
**Split below**, **Close** and **Back to four views**. Space does the same as filling the space for what is under the mouse, and brings
everything back; so does the button in the corner of a place that is alone.

A panel can open the same menu from something it draws itself, with lines of its own on top. A view does so from its name:

```csharp
if (ui.PlaceMenu("look", "Look", open: isPressed, () => looks) is { } chosen)
{
    Use(chosen);
}
```

A panel is open once: choosing it in that menu moves it there. One that has something of its own to show in every place can be open as
often as the person likes. It says so, and Fluint does the rest:

```csharp
public bool AllowsCopies => true;

// For the menu. The state is what makes a copy show this.
public IReadOnlyList<PanelVariant> Variants => [new("hot", "Hot", Shows("hot")), new("cold", "Cold", Shows("cold"))];

private static JsonElement Shows(string what) => JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["shows"] = what });

public void Draw(IPanelUi ui)
{
    // ui.Panel is the copy, ui.State what it shows, ui.Note what it has remembered.
}
```

| | |
|---|---|
| **id** | the first copy is `my.panel`, the others `my.panel#2`, `my.panel#3`. `my.panel:hot` is whichever copy shows that and was used last |
| **state** (`IPanelLayout.Change`) | belongs to the layout: it is saved with the workspace, and undone with the layout |
| **note** (`IPanelLayout.Note`) | is remembered in the same place, but is nothing to undo: where a view looks, how far something is scrolled |
| **former ids** (`IEditorPanel.FormerIds`) | names from earlier versions, so that a saved layout opens as it was |

Keep nothing about a copy in a field without its id: there is one object for all of them.

## When a panel fails

The error is shown in its place with a button to try again, and is written to the log once. The other panels carry on. An agent
sees the same text and button (`panel-press my.panel retry`). A new version of the module starts without the problem.

## Workspaces

A workspace is an arrangement of panels with a name. It is data, and a module can bring one:

```csharp
public sealed class LightingWorkspace(ILocalizationManager language) : IPanelWorkspace
{
    public string Id => "lighting";

    public string Title => language.Fetch("sample.workspace.lighting", "Lighting");

    public int Order => 20;

    // The 3D view, and at its right a fifth of the space with two tabs.
    public PanelArrangement Arrangement => new(new PanelSplit(PanelDirection.Across, 0.8f,
        new PanelTabs(["map.view:3d"]), new PanelTabs(["sample.lights", "map.details"])));
}
```

The person switches in the menu View or with Cmd+9. The menu View also opens and closes panels, puts the layout back, saves it
under a name and takes the newest change back. The layout belongs to the person and not to a level, so it is stored in the
application database (`IStateStore`). When what is stored there cannot be read, or its workspace is gone, the built-in one is shown.

### What the window starts with

The workspace `views` has only the four views. Objects, Details, Files, Script and Chat have their places around them in
`PanelArrangement.Closed`, for when somebody calls them; the workspace `map` has them all open. A place beside panels that are all closed
is none: then the place that the workspace has for the panel counts, and without one the right side.

There is one line above the panels: the menu, the level, the tool in use when it is not Select, a question that waits, what is selected
and who else is here. There is no tool bar. Tools and settings have keys, and are in the menu and in the Commander.
The small keyboard beside the menu shows [what every key does](key-map.md).

What there is to say comes up at the bottom and goes again: messages with their Undo, what the tool in use can do, sizes. It is the
panel `map.line`, so agents read it and press its Undo like everything else. An overlay of a module (`IPanelOverlay`) at the same edge
stands above it. One that is only there to be read sets `OverlayPlace.LetsThrough`, and the mouse reaches what is below.

### Panels on keys

| Keys | |
|---|---|
| Cmd+1 to Cmd+5 (Ctrl on Windows and Linux) | Objects, Details, Files, Script, Chat |
| Cmd+0 | only the views, and again for everything that was there |
| Cmd+9 | the next workspace |

A tap opens a panel and keeps it, or closes the one that is there. Held down, the keys only show a panel, and it goes when they come up. They
also work while a text is written. Like all keys they have names in the settings file for key bindings (`map.panel.objects`), and the menu
View shows them.

What the screen shows only for now is `IPanelLayout.Glimpse`. It is no change of the layout, so it is not saved and has no undo:

```csharp
layout.Glimpse = layout.Glimpse with { Tall = "sample.notes" }; // It gets the space of the panels above and below it.
```

A panel with a place to write says `IsTallWhileTyping`, as Chat does: it has the whole side while the person types in it, and is small
again once the mouse is somewhere else.

Opening, closing or moving a panel ends `OnlyViews`, so that the person sees what an agent has opened for them.

| Command | Access | |
|---|---|---|
| `workspaces` | Read | those there are, and which one is shown |
| `layout` | Read | what is beside, below and behind what, and how much of the space it has |
| `workspace-switch <workspace>` | Write | shows another one |
| `workspace-save <name>`, `workspace-delete <workspace>` | Write | keeps this layout as a workspace, or forgets one |
| `panel-open <panel>`, `panel-close <panel>` | Write | a panel comes back to where it was |
| `panel-move <panel> <side> [beside]` | Write | `details right 3d`, `details tab objects`, `details float` |
| `panel-show <place> <panel>` | Write | changes what a place shows: `2 front`, `details script` |
| `panel-split <place> <side> [panel]` | Write | divides a place: `1 right 3d`. Without a panel both halves show the same |
| `panel-alone [panel]` | Write | fills the space of the views with one, and brings all back |
| `layout-only-views [on]` | Write | hides all panels that are not views for now, or shows them again |
| `layout-reset [--only views]`, `layout-undo` | Write | back to the beginning, only the views back to four, or one change back |

The last part of an id is enough when it is clear: `details` for `map.details`. A view is named by its number or its direction. At least
one place always stays. The line at the bottom tells the person who changed the
layout, with an Undo beside it. That history is separate from the one of the level. An agent rearranges the screen only when
the person asked for it, and never while something is dragged or a question is open: such a change waits until then.

**The question for permission is not a panel.** No layout command can cover, move or close it, and `panel-press` cannot reach it.

## Showing a panel

`IPanelLayout.Draw(frame)` shows the whole arrangement in a part of a window. `PanelFrame.Update` is called before the
first panel is drawn and says which panel the mouse is on, so that a view only gets a mouse that is meant for it.

`IPanelHost.Draw("sample.lights")` draws one panel into the ImGui window that is open. `IPanelUi` does not know about panels,
so anything else that describes settings can use the same controls.
