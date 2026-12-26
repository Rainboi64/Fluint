# The wheel

Everything that fits what you are doing now is on **Q**. There are two ways to use it, and you can mix them:

| With the keys | |
|---|---|
| tap Q | the wheel opens and stays |
| a letter | does what has that letter. If there is more behind it, the wheel shows that, and the next letter chooses |
| Esc, or Q again | closes it |

| With the mouse | |
|---|---|
| hold Q, move, let go | does what is in that direction, however far |
| move past the edge | opens what is behind a slice. Come back, and it closes |
| let go in the middle | nothing |

`Q J M` puts a motor on what is under the mouse, `Q D M` mirrors the selection, `Q V T` looks at it from above. Typed quickly it is done before
anything is drawn. A small line at the edge of a slice says that there is more behind it. What is used most is straight on, so a long flick finds it.

Every slice shows its letter. If the letter does the same without the wheel, it has the colour of the theme: next time you do not need the Q.

## What is on it

The middle says what the wheel is for. The first of these that fits is taken:

| | |
|---|---|
| **A tool is in the hand** | what the tool can do now: its shapes, sizes and ways, Done, and Put away |
| **[Edit mode](edit-mode.md)** | what can be done with the picked corners, edges or faces |
| **The level plays** | Pause or Go on, Keep, Stop, Start over |
| **A joint is selected** | what fits that joint: motor, speed, stiffness, what it sits on. See [Machines](machines.md) |
| **Something else is selected** | the edits for whole objects |
| **Nothing is selected** | what can be made |

| | Nothing | Objects | Corners, edges | Faces |
|---|---|---|---|---|
| up | Block `B` | Move `G` | Move `G` | Move `G` |
| up right | Room `R`; behind it Arch and Stairs | Turn `R` | Turn `R` | Turn `R` |
| right | Cylinder `C` | Resize `S` | Resize `S` | Resize `S` |
| down right | [Measure](measuring.md) `D`; behind it Guide | Duplicate `D`; behind it Mirror, [Repeat](repeat.md) and Group | | Pull out `E` |
| down | Brush `P` | Material `A` | | Material `A` |
| down left | Light `I` | Cut `C`; behind it [Combine](combine.md) and Round | Round `O` | Fit image `F` |
| left | [Machine](machines.md) `J` | Machine `J` | | Inset `I` |
| up left | [Walk](moving-around.md#walking) `W` | Edit `E` | | Delete `X` |

The same thing is always in the same place and has the same letter, so the hand can learn it. A place with nothing that fits stays empty; nothing else moves there.
What does not work just now is faint, and says why.

While something follows the mouse, after Move for example, the wheel has Done, Put back and the direction. What you move waits while your hand is on the wheel.

## The view

Three small plates below the ring are there in every context. View and Look are about the view that the mouse is in, see [Views](views.md) and [Looks](view-looks.md).
Keys shows [what every key does](key-map.md):

| | |
|---|---|
| `Q V` and then | `3` 3D, `T` top, `F` front, `L` left, `R` right, `B` back, `D` bottom, `W` fill the window, `4` back to four views |
| `Q V V` | back to the direction before. The same again goes there once more |
| `Q L` and then | `S` Sketch, `R` Render, `N` Lines, `C` Colours, `O` Solid, `W` Wireframe, `X` X-ray, `B` Blueprint |
| `Q L L` | back to the look before |
| `Q /` | the keyboard with what every key does |

Opened low in the window, the wheel moves up a little when it would lie over a message at the bottom.

## Other letters

Every letter can be changed like the other keys. In the settings of the keys it is called `wheel.` and then the id of the slice, which `panel-wheel` tells. They are written there the
first time a slice was on the wheel. The key of the wheel itself is `map.wheel`.

The letters belong to the wheel only while it is open. While the right mouse button is down, Q flies down as before, while you type it writes a Q, and while
you [drive](moving-around.md) something the wheel stays away.

[Cmd+K](commander.md) finds the same things by name and shows their keys beside them.

## For a tool

The wheel knows no tool. A tool of the map editor says itself what it has on it, and is asked on every frame while the wheel is open:

```csharp
public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
{
    return
    [
        new WheelSlice("rope.thick", "Thick", Key.T, () => _width = 0.1f) { Place = WheelPlace.Up, IsSet = _width == 0.1f },
        new WheelSlice("rope.colour", "Colour", Key.C, null) { Place = WheelPlace.Right },
        new WheelSlice("rope.red", "Red", Key.R, () => _colour = "red") { Behind = "rope.colour" },
        new WheelSlice("rope.blue", "Blue", Key.B, () => _colour = "blue") { Behind = "rope.colour" }
    ];
}
```

- A slice has either a `Place` on the ring, or the id of the slice that it is `Behind`. That can be one of another module.
- A slice that others are behind and that has a `Run` itself stands in the middle of them as well, with the same letter. `IsUsual` puts another one straight on.
- No two letters alike in one ring. `V`, `L`, `Z` and `J` are taken there: the view, its look, Put away and the machines. `WheelChoices` makes slices for numbers and
  for names that nobody has given a letter.
- `Action` is the name of the key binding that does the same. The wheel, the search and everybody else show its keys then.
- `Problem` says why it does not work now. The slice keeps its place, and choosing it says this.
- `OtherWords` are words that somebody might search for.

"Put away" is added to every tool by itself.

## For a module of the map editor

A module adds slices with `IMapSlices`. The module scan finds it, and without the module they are gone:

```csharp
public sealed class Weigh : IMapSlices
{
    public IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheel wheel)
    {
        return wheel.Kind == MapWheelKind.Objects
            ? [new WheelSlice("weigh", "Weigh", Key.W, () => Begin(context)) { Behind = "copy" }]
            : [];
    }
}
```

`wheel.Kind` is which of the contexts above it is. A module whose things are something of their own, like the joints of a machine, answers `TitleOf` when one of them is selected, and the wheel is
for that. `IMapContext.OpenedAt` is where the mouse was when the wheel was opened. When two want the same place, the editor's own comes first, then the others in the order of their class names.

## For a panel

The wheel is a part of the UI library and knows nothing of levels. It asks the panel that has the keyboard, or else the one under the mouse: `IEditorPanel.WheelOf` returns a `WheelOffer`, the title for
the middle and the slices. Null means no wheel. The [script panel](script-panel.md) does this. A panel with keys of its own says them in `IEditorPanel.ActionsOf`.

`Run` should be the same method that a key or a menu calls. The window calls `IWheel.Draw` once at the end of each frame. The wheel keeps no slice from one frame to the next, so a panel or a module can
be [replaced](module-hot-swap.md) while it is open.

## What can be done now

There is one list of everything that can be done at this moment, what it is called and which keys do it: `IPanelHost.ActionsOf(panel)`. It has the wheel in it, the menus, and what has a key but no line in a menu.
Keys that have another meaning just now, while somebody walks or something follows the mouse, are not in it. The search and [the picture of the keyboard](key-map.md) ask this list.

An agent reads the wheel with `panel-wheel <panel>`, with the letters that lead to each slice. It does those things with the commands for them.
