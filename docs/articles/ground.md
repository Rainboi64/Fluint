# Ground

Ground is land, snow or sand that is shaped by hand: one object, smooth, with a height in every square metre. It has only an upper side. For a floor with edges use a block.

```
level-edit {"op": "create_ground", "name": "land", "size": [128, 128], "material": "grass"}
level-edit {"op": "shape_ground", "ground": "land", "how": "raise", "points": [[0, 0, 0], [20, 0, 5]], "size": 12, "strength": 3}
```

| `create_ground` | |
|---|---|
| `size` | from west to east and from north to south, in metres |
| `cell` | the side of the squares it is made of, 1 m unless said. Smaller ones show finer shapes and take more room. There can be 2048 along each side |
| `position` | its middle |
| `material`, `name`, `group` | as for every object |

## By hand

The tool **Sculpt** (`T`): hold the button down on the ground, and it goes on for as long as you hold it.

- It **raises**, **lowers**, **smooths** towards what is around, or **flattens** towards the height where the stroke began. Choose it in Details or on the [wheel](wheel.md).
- **Shift** turns raising into lowering and back.
- **Scrolling** changes how wide it is.
- **Escape** gives the stroke up.

One stroke is one undo step. `shape_ground` is the same for agents: `points` is one place or a line, `size` how wide, and `strength` metres for raising and lowering, and 0 to 1 for the other two.

## In the level

- Things stand on it, copies are placed on it, the [brush](brush.md) paints on it, one [walks](moving-around.md#walking) on it, and `floating` in `level-check` counts it as something to stand on.
- It can be selected, moved, copied, hidden, put into a group or a layer, and exported. It cannot be turned, scaled, repeated or put into a prefab, and says so.
- Any material works on it. A [script](materials.md#a-script-as-a-material) can look at how high and how steep a place is: `land.script` in `samples/world` has sand at the sea, rock where it is steep, and snow on top.

`samples/world` is an island to try, with a sea, a village and stones that are copies of two prefabs.

## Parts

| | |
|---|---|
| `Ground`, in `Fluint.Layer.Levels` | the component: a material and `GroundHeights` |
| `GroundHeights` | the heights in tiles of 64 × 64. It never changes; `With` gives another one that shares every tile that is the same. So an undo step, a message to others and the graphics card only get the tiles that were touched |
| `HeightField` | the smooth form where it lies: the height under a place, the nearest point, and where a ray hits it |

`LevelDocument.GroundOf` gives the form of an object, or null. In the file of the level each tile is one packed text, and flat ones are very short.
