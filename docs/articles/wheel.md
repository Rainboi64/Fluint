# The wheel

Hold **Q**, and what fits to the selection opens around the mouse. Move towards one and let go. Whoever knows where something is flicks:
press, move, let go, without waiting for the picture.

| You | |
|---|---|
| hold Q | the wheel opens |
| move, in any direction and as far as you like | the slice in that direction is chosen; its name is in the middle |
| let go of Q | does it |
| let go in the middle, or Esc | nothing |
| Q again, right after that | the next [page](#pages) |

**What is offered** depends on what is selected:

| | Nothing | Objects | Corners, edges | Faces |
|---|---|---|---|---|
| up | Block | Move | Move | Move |
| up right | Room | Turn | Turn | Turn |
| right | Cylinder | Resize | Resize | Resize |
| down right | Stairs | Copy | | Pull out |
| down | Brush | Material | | Material |
| down left | Light | Cut, or Combine with several blocks | Round (edges) | Fit image |
| left | [Measure](measuring.md) | Repeat, or Group with several objects | | Inset, or Repeat hole in the wall of a hole |
| up left | [Walk](moving-around.md#walking) | Edit | | Delete |

The same edit is always in the same place, so the hand can learn it. A place with nothing that fits stays empty; nothing else moves there.
What does not work just now is faint, and says why.

- **Move, Turn, Resize, Pull out, Inset and Round** then follow the mouse, as after G, R, S, E, I and O. A click ends them, Esc takes them back.
- **Material** opens a list at the mouse. With faces picked it is for those only.
- **Measure** takes the tool for [dimensions](measuring.md). Without its module, Arch is there.
- **Cut** takes the block tool. Draw on the block, then move or scroll into it; a click cuts.
- **Repeat** shows it several times, in a row, a grid, around an axis or mirrored. See [Repeating and mirroring](repeat.md).
- **Combine** joins the selected blocks, or leaves what they share, or takes one away from the other: scroll to choose, a click takes it. See
  [Combining blocks](combine.md).
- **Edit** opens the block in [Edit mode](edit-mode.md).

While the right mouse button is down, Q flies down as before. While you type, it writes a Q. Beside the border of the window the wheel moves in, so that
all of it can be seen; the mouse stays where it is. The key is `map.wheel` in the settings of the keys.

## Pages

Eight places are not many. When there is more, a quiet line below the wheel says so: "Q again: Machine". Let go in the middle and press Q again, or click that line. The same key goes back.
The first page always opens first, and its places never change.

**Machine** is for what is under the mouse, or else for what is selected: point at a wheel, Q, Q, up, and it has a motor. Clockwise from the top: Motor, Hinge, Slider, Spring, Loose, Cable, Gears, Cam.
When it is clear what is meant, it is done at once. Otherwise the tool begins with that thing, and the line at the bottom says what to click. See [Machines](machines.md#with-the-mouse).

## For a panel

The wheel is a part of the UI library, and knows nothing of levels. It asks the panel that has the keyboard, or else the one under the mouse:

```csharp
public IReadOnlyList<WheelSlice> WheelOf(string panel)
{
    return
    [
        new WheelSlice("run", WheelPlace.Up, "Run", Run),
        new WheelSlice("stop", WheelPlace.Down, "Stop", Stop) { Problem = _isRunning ? null : "Nothing runs." }
    ];
}
```

It is asked on every frame while the wheel is open, so the answer can depend on anything, and must be quick. `Run` should be the same method that a key or a menu
calls. A slice with a `Problem` keeps its place, is faint, and is not run. With an empty list the key does nothing in that panel.

The window calls `IWheel.Draw` once at the end of each frame and says where the mouse is and whether the key is down. The wheel keeps no slice from one frame
to the next, so a panel can be [replaced](module-hot-swap.md) while it is open.

The [script panel](script-panel.md) does this: with nothing selected the wheel adds boxes, and with a box selected it does something with it.

An agent reads the same with `panel-wheel <panel>`. It does those things with the commands for them.

## For a module of the map editor

A module adds slices over the views with `IMapSlices`. The module scan finds it, and without the module they are gone:

```csharp
public sealed class Measure : IMapSlices
{
    public IReadOnlyList<WheelSlice> Of(IMapContext context)
    {
        return context.Session.Selection.Editing == ElementKind.Edges
            ? [new WheelSlice("measure", WheelPlace.DownRight, "Measure", () => Begin(context))]
            : [];
    }
}
```

Something with several slices of its own gives them a page: `new WheelSlice(...) { Page = new WheelPage("machine", "Machine") }`. Slices with the same page id are together, and the title is what the line
calls it. `IMapContext.OpenedAt` is where the mouse was when the wheel was opened.

Each page has eight places. The editor's own slices come first, then those of modules in the order of their class names. When two want the same place, the first one has it
and the other is not shown.
