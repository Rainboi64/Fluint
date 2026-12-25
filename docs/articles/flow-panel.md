# The flow panel

Here a [flow](flows.md) is drawn: boxes, wires between them, and settings on the boxes. A double click on a `.flow` file in the Files panel opens it beside the 3D view, so that you see what it does while you change it. The flat views come back as they were when the panel is closed. It is a panel like all others, so it can be put anywhere, and then it stays there.

> New things are drawn as [scripts](script-panel.md), whose panel is on the key that this one had. This one is only here for the flows there are, until they are moved over.

## With the mouse and the keyboard

| | |
|---|---|
| Move and zoom | right or middle drag, wheel. On a touchpad two fingers, and pinch. `F` shows everything |
| Add a box | `Space` or a double click on free ground, then type a part of its name and press Enter |
| Connect | drag from one port to another, or onto the box. On free ground you are offered the boxes that fit there |
| Select | click, Shift+click, or drag a rectangle |
| Change a number | drag it on the box. Shift is ten times faster, Alt ten times slower |
| Change anything else | click it on the box, or use the fields beside or below the drawing |
| Use a setting of the flow in a box | right click on the row of the setting |
| Copy, cut, paste, duplicate | Cmd or Ctrl with `C`, `X`, `V`, `D`, also from one flow into another |
| Remove | `Delete`, also for a wire |
| Undo, redo | Cmd or Ctrl with `Z`, and with Shift+`Z`. Every flow has a history of its own, and the level has another one |

The colour of a port says what goes through it, and the mouse on it explains the rest. A wire that does not fit says why while you pull it. A box with a mistake has a red edge, and the sentence above the drawing says what is wrong.

"Tidy up" puts the boxes in order from left to right. A file that says nothing about places is shown like that by itself.

## Inside of a box

`Tab` or a double click goes into the selected box, and `Tab` with nothing selected goes out again. The buttons above the drawing are the way you came: `tree > branches`.

A box with C# opens in your code editor. When you save it there, the module is built, tested and swapped in, and a flow that runs goes on with the new box. This needs the source of the module, see [Replacing modules](module-hot-swap.md). The boxes that come with Fluint have none, and the panel says so.

With several boxes selected, "Make a box of these" moves them into a new flow and puts one box in their place. Other flows can use it too.

## Trying it

Play, Pause, Step, Restart and Stop run the flow on the open level. The numbers on the wires are how many things went through, and the value of one of the last. A box that works with a layer of the grid has a small picture of it while the flow runs.

A flow that grows [living things](living-things.md) has no Play. "Grow one in the level" plants one, and all of this flow in the level grow again with every change. Its boxes draw what they made: a trunk, its branches, the leaves. It is the one that is selected, or the first in the level, and at most 64 of its parts. Without one in the level there is nothing to draw.

**Every change is in the file at once.** There is no saving, and undo takes a change back in the file too. A flow that runs goes on with the new rules from its next tick. If they cannot run, it keeps the old ones and says why. Restart begins again from the level as it was.

When somebody else changes the file, with Git, a text editor or a command, the drawing follows, and the change is a step in the history. When the file cannot be read any more, the panel shows the last flow that could be, and writes nothing until the file is right again.

## For agents

| Command | Access | |
|---|---|---|
| `flow-show [flow]` | Read | boxes, wires, settings, mistakes and history. Without a name the flow that is open, and what is selected |
| `flow-edit <changes>` | Write | adds, removes, moves, renames, sets, connects and cuts, all in one step |
| `flow-undo`, `flow-redo` | Write | the history of the flow |
| `flow-new`, `flow-gather` | Write | an empty flow, or a box of several boxes |
| `flow-open [flow]` | Write | shows a flow to the person |

They work without the panel. The panel itself can be read and used with `panel-read flow` too: every box is a row, and every setting a field.

## Parts

| | |
|---|---|
| `IFlowEditor` | the only way to change a flow. It checks, writes the file and keeps the history |
| `FlowDrawing` | a flow as it is now, with places and mistakes |
| `FlowDesk`, in `LevelWorkspace.Flows` | the histories, and what the panel shows. It is data, so modules can be replaced while a flow is open |
| `FlowBoxShape`, `FlowLayout` | how large a box is, where its ports are, and the tidy order |
| `IFlowRunner.Look` | the small picture of a layer |
| `FlowWireStatus.Forms` | some of the spaces that went through a wire while something grew, for the pictures on the boxes |

The panel is the module `Fluint.Flows.Panel`, and the edit model is `Fluint.Flows.Editor`. Without the panel everything else works.
