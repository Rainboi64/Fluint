# Repeating and mirroring

Things can be there several times: in a **row**, in a **grid**, **around** an axis, or once more on the other side of a **mirror**. The first
one is real. All others show it, so changing the first changes all of them, and how many there are can be changed at any time.

For a single copy there is also [copy and paste](copy.md).

![Nine columns around an axis, selected, with their numbers in Details](images/repeat-around.png)

## By hand

Select something and press **M**. The others are there at once and follow the mouse.

| You | |
|---|---|
| move | how far apart and in which direction, where the axis is, or where the mirror is |
| M again | the next arrangement: row, grid, around, mirror |
| scroll, or digits | the number that the label at the mouse shows first: the distance, or how many around an axis |
| N | scrolling and digits are for another number: how many, how many rows, the angle |
| X, Y, Z | only this direction, or an axis in this direction |
| click, or Enter | takes it, as one undo step |
| right click, or Esc | nothing has happened |

The axis, the distance and the mirror catch corners, middles, centres and edges of other things. Cmd or Ctrl switches that and the grid off.

The view can be moved meanwhile. The same is on the [wheel](wheel.md) behind Duplicate, `Q D R` to repeat and `Q D M` to mirror, and in the menu Tools. Details shows
the settings of the tool: what goes around an axis can also **rise**, like spiral stairs, or stay **upright**, like the cabins of a Ferris wheel.

Later, with the repeat selected:

- **Handles** in the views change the distance, the angle, the axis and the mirror.
- **N**, then scroll or digits, changes how many there are.
- **Details** has every number.
- A **double click** goes inside. There is only the first, an ordinary object: move it, paint it, cut it, or put more things beside it.
- **Make plain**, in the menu Object, turns all of them into ordinary objects in a group. They look the same and no longer follow the first.

## What a repeat can do

A repeat can be in a group, in a [prefab](prefabs.md) and in another repeat. It is saved with the first and the numbers only. There can be 10 000.

| | |
|---|---|
| Lamps | each of them shines |
| [Loose things](loose-things.md) | each falls by itself. When the first has several loose things in it, each of the others falls in one piece |
| [Scripts](scripts.md) | a script on the repeat moves all of it. A script on the first moves the first only |
| [Joints](machines.md) | a joint can hold the whole repeat |
| "Keep it like this" | when they no longer lie as the numbers say, they become ordinary objects |
| [Dimensions](measuring.md) | on the first they hold on to its corners. On another one they hold on to that place of that one, and go where the numbers put it |
| Export | the file has all of them |

One cannot cut or paint one of the others alone. Make the repeat plain first.

## Holes

In [Edit mode](edit-mode.md) **M** repeats a hole of the block. Pick a wall of the hole, or press M and click one. Everything else is as above, and an
axis near the middle of the block goes exactly there: six screw holes in a flange are one click. In a turned block the numbers go along its sides.

![A hole in a round plate, repeated eight times around the middle](images/repeat-holes.png)

**Holes do not stay alive.** They are cut once, and changing the first afterwards does not change the others. As long as nothing else was done, Details
has their numbers, and changing one cuts them again in the same undo step.

The hole must go straight into a flat side, or through the block. One with steps is not repeated. Holes beside the block are left out, with a warning.

## As operations

```json
{"op": "repeat", "objects": ["post"], "count": 12, "step": [2, 0, 0], "name": "fence"}
{"op": "repeat", "objects": ["cabin"], "kind": "around", "count": 8, "at": [0, 10, 0], "axis": [0, 0, 1], "upright": true}
{"op": "repeat", "objects": ["wing"], "kind": "mirror", "at": [0, 0, 0], "axis": [1, 0, 0]}
{"op": "set_repeat", "object": "fence", "count": 20}
{"op": "make_plain", "objects": ["fence"]}
{"op": "repeat_holes", "object": "flange", "faces": [7], "kind": "around", "count": 6}
```

What is left out gets a sensible value. `repeat_holes` takes any wall of the hole. `level-describe` has the ids of the faces, and says of a repeat what
kind it is and how many it shows.

| Code | |
|---|---|
| `out_of_range` | too many, or all at the same place |
| `no_hole` | the face is not in a hole, or the hole does not go straight in |
| `misses` | no other hole would touch the block |
| `falls_apart` | the holes would cut the block into pieces |

## How it works

A repeat is a group with one more component, `Repeat`: the kind and the numbers. Its place is the axis, the mirror or the directions of the grid.
`LevelDocument.Repeats` calculates what it shows: one shape for all copies, and a place for each. So a thousand of them are one mesh that is drawn a
thousand times, and with other numbers only the places are calculated again.

`SolidHole` finds a hole from one of its walls. A hole that touches nothing on its way only opens one or two faces, so `ClearHoles` writes its walls
down directly. All others are cut by the engine for [combining blocks](combine.md).
