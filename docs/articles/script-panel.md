# The script panel

Here a [script](scripts.md) is drawn: boxes, white wires for the order, coloured wires for values. A double click on a `.script` file in the Files panel opens it beside the 3D view, and Cmd+4 (Ctrl+4 on Windows and Linux) shows the panel or hides it. "Scripts" at the top leads to the list of all scripts of the project, where a new one can be made.

There is no saving. Every change is in the file at once, and a script that runs goes on with it from its next moment. If it has mistakes, the run keeps the rules it had.

## With the mouse and the keyboard

| | |
|---|---|
| Move and zoom | right or middle drag, wheel. On a touchpad two fingers, and pinch. `F` shows everything |
| Add a box | `Space`, a double click or a right click on free ground, then type a part of its name. Or hold `Q` for the [wheel](wheel.md) |
| Connect | drag from one pin to another. Let go on free ground, and only the boxes that fit are offered; the one you choose is connected |
| Move a wire | drag its end at the input to another place, or off it to take the wire away |
| Point at something | drag it from the list of objects into the drawing, or choose it with "+ Item" at the right. A wire pulled from it offers [what it has](properties.md) |
| Type a value | click it on the pin. A pin with a wire has none |
| Select | click, Shift+click, or drag a rectangle. A wire can be selected too |
| Go inside a function | double click, or `Tab`. The path at the top leads out again, and so does `Tab` with nothing selected |
| Copy, cut, paste, duplicate | Cmd or Ctrl with `C`, `X`, `V`, `D`, also from one script into another |
| Comment | `C`. With boxes selected it goes around them, and moving it takes them along |
| Remove | `Delete`, also for a wire |
| Undo, redo | Cmd or Ctrl with `Z`, and with Shift+`Z`. Every script has a history of its own, and the level has another one |

A wire that does not fit says why while you hold it. "Tidy up", in the menu of the right mouse button, puts the boxes in order from left to right, so that everything is to the left of what needs it.

**Mistakes** are written at the box they are in, while you draw. A script with mistakes is saved like any other, it only cannot be started.

**On the wheel**, with nothing selected: If, For each, Set, Get, Maths, Call, Event, Search. With something selected: Go inside, Unplug, Copy, Comment, Function, Delete.

## Details

What is selected is shown in the same Details panel as the objects of the level: a box with all its inputs, a wire, a comment, a variable, a function, or with nothing selected the script itself with its beat and its grid. A click on an object in a view brings that back.

## Variables and functions

They are in the list at the right. `+` adds one. Selected, its name, type, first value and limits are in the Details, also who has it (the script, every cell, or every run), whether it is a setting, and whether it is [shared in the level](shared-values.md). A new name goes to every place that uses it, for a function also in other scripts.

Drag a variable into the drawing to get or set it, and a function to call it. "Make a function of it" moves the selected boxes into a new function and puts one box in their place.

## Trying it

Play, one moment, Stop, and From the beginning are for the script that is open, whatever else runs. If it runs more than once on the level, there is a list with the names of its runs, and everything is about the one that is chosen. The speed can be changed while it runs.

**On objects.** A script that is [on objects of the level](scripts.md#on-objects-and-in-prefabs) has no run of its own. It plays with the level, so the buttons are those of the whole level: Play, one beat further, Stop, which puts everything back, and from the beginning. The speed cannot be changed there. What is shown is what it does on the object that is selected, or in the selected copy of a prefab, and otherwise on the first one that has it.

**What happens now.** While it runs, the white wires that were used last are bright and the others faint, and the values are written at the pins. A script that runs for every cell or object goes another way for each of them, so select an object in a view, or click the place where the cell is. What happens only once is shown in any case. After Pause, take one step to see it for another cell.

A script that grows [living things](living-things.md) has no Play. "Grow one" puts one into the level, and all of them grow again with every change.

A script that is a [material](materials.md#a-script-as-a-material) has no Play either: every change shows at once on whatever is made of it. A mistake is written at its box, and the last version without one stays in the views.

## For agents

| Command | Access | |
|---|---|---|
| `script-show [script]` | Read | the lines of the file, mistakes and history. Without a name the script that is open, and what is selected |
| `script-edit <changes>` | Write | adds, removes, moves, renames, sets, connects, cuts and gathers, all in one step |
| `script-undo`, `script-redo` | Write | the history of the script |
| `script-new` | Write | an empty script |
| `script-open [script]` | Write | shows a script to the person |

They work without the panel. What an agent changes glows in the drawing for a moment, and is a step in the same history with its name. The panel can also be read and used with `panel-read script`: every box is a row, and every value a field.

## Parts

| | |
|---|---|
| `IScriptEditor` | the only way to change a script. It checks, writes the file, keeps the history and tells the runs |
| `ScriptChange` | one change: add a box, connect, rename a variable. The panel and `script-edit` make the same ones |
| `ScriptDrawing`, `ScriptReading` | a script as it is now, with its mistakes and the pins of its boxes |
| `ScriptDesk`, in `LevelWorkspace.Scripts` | the histories, and what the panel shows. It is data, so modules can be replaced while a script is open |
| `ISelectionDetails`, `SelectionDesk` | how a panel shows its selection in the Details, see [Panels](panels.md) |
| `IScriptRunner.Watch` | which way a run went for one cell or object. The event is run once more for only that one, by code that writes down what it does. The run itself is the same whether somebody looks or not |

The drawing itself is the general [node editor](node-editor.md). The panel is the module `Fluint.Scripts.Panel`, and the edit model is `Fluint.Scripts.Editor`. Without the panel everything else works.
