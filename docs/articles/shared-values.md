# Shared values and surfaces

A script can have variables that belong to the **level**. Every script that names `Water` means the same water. So rules meet that know nothing of each other: rain carves the ground, people settle where it is wet, and what hits the ground leaves a hole that the next rain flows into. Nobody joins these scripts by hand.

```
script-values                   every shared value: who reads it, who changes it, and what it is now
level-edit {"op": "set_grid", "grid": "ground", "size": [128, 1, 128], "at": [-64, 0, -64], "cell": 1}
level-edit {"op": "set_value", "value": "Height", "type": "number", "grid": "ground", "default": 2}
level-edit {"op": "create_surface", "name": "land", "value": "Height", "material": "land"}
level-edit {"op": "shape_surface", "surface": "land", "how": "raise", "points": [[0, 0, 0]], "size": 12, "strength": 1}
machine-keep                    writes what is there now into the level, as one undo step
```

## In a script

```json
{"fluint_script":1,"about":"What is wet dries.","beat":0.1,"grid":{"name":"ground","size":[128,1,128],"at":[-64,0,-64],"cell":1}}
{"variable":"Water","type":"number","per":"cell","of":"level","min":0}
{"variable":"Wind","type":"number","of":"level","default":1}
{"name":"beat","box":"every-cell","set":{"near":"Water"},"then":"dry"}
{"name":"dry","box":"set:Water","from":{"to":"less"}}
{"name":"less","box":"times","from":{"a":"water"},"set":{"b":0.97}}
{"name":"water","box":"get:Water"}
```

| | |
|---|---|
| `"of":"level"` on a variable | it belongs to the level. Without it, the variable is the script's own, as before |
| `"per":"cell"` with it | the level has one in every cell. Then the grid of the script needs a name |
| `"name"` in the grid | the grid belongs to the level. A grid without a name is only for this script |
| a grid with only a name | somebody else has to bring it: `"grid":{"name":"ground"}` |

**What is already there is used, and what is missing is brought along.** The level goes first, then the scripts in their order. So a script works in an empty level, and in one that has a ground of another size it uses that.

Two that mean different things by one name are an error that names both: *"Water" is a number in scripts/rain.script on sky, and a truth in scripts/pond.script on pond.* It is never guessed.

A script with shared values runs while the level plays. `script-start`, which runs a script into a level at rest, refuses it, and so does a living thing.

## Several change the same value

1. Everybody sees what it was **before** the moment.
2. First everything is **set**, in the order of the scripts (see [Order](scripts.md#order)). The last one counts.
3. Then everything that was **added** is added up, on top of that.
4. Then the limits of the value count.

The result is the same on every number of cores. `rain` can add water while `dry` sets it to a little less than it was: both happen.

## Who does what

`script-values` lists every value with the scripts that read it, set it and add to it, and what does not fit together. Details shows the same for the selected object, and for the whole level when nothing is selected.

## Grids of different size

A script calculates in its own grid. What it reads from another one is what the cell has **in which the middle of its own cell lies**. A flat grid stands for every height. Outside there is the default.

A box that takes a cell (`get:Water` with a wire to `cell`) means a cell of the grid of the script. Only the grid with the same name can be written to. A script that has to write to two grids is two scripts.

## Empty cells

`every-cell` has an input `near`: the name of a variable of cells. Then it only runs for cells that have something of it (anything but 0), and for those beside one. Everything else is skipped many cells at a time.

## A surface

A surface is an object: a smooth ground over a flat grid, in every cell as high as a value says, in metres above the grid. `Height` is only a name. Snow, lava or a wave are the same thing with another one, and several can lie over each other.

- Things stand on it, copies are placed on it, brushes paint on it, and [loose things](loose-things.md) fall on it and roll down. In a script, `ground-below` says where it is.
- Its material can be a script. `get:Water` in a [script that is a material](materials.md#a-script-as-a-material) is the water at the point that is drawn, smooth between the cells. On an object that is no surface it is the water of the cell that it is in.
- Only tiles of 64 × 64 cells in which something has changed are sent to the graphics card and to the calculation of collisions.

### By hand

`shape_surface` raises, lowers, smooths or flattens, and so does the tool "Shape". What a person does that way is **a layer of differences on top**. What scripts make of the ground stays under it, and both are saved apart: `clear_shaping` takes the layer away.

While the level plays, the layer can be changed too, and the rain flows into the new valley at once. It stays when the level stops, because a person did it.

## Play, Stop, and keeping it

Playing changes nothing in the level, and Stop puts it back. `machine-keep` writes what is there now into it, as one undo step: places of loose things, and all shared values. Only tiles that are not the default are in the file, packed, one line for each.

## In the file of a level

Values, grids and cells are lines like all others, and no objects:

```json
{"id":"…","fluint.grid":{"name":"ground","east":128,"up":1,"south":128,"at":[-64,0,-64],"cell":1}}
{"id":"…","fluint.value":{"name":"Height","type":"number","grid":"ground","default":"2"}}
{"id":"…","fluint.cells":{"value":"Height","tile":5,"isByHand":true,"cells":"7cEBDQ…"}}
{"id":"…","fluint.name":{"value":"land"},"fluint.surface":{"value":"Height","material":"land"}}
```

## An example: a small world

`samples/world` is a project of scripts, materials and prefabs only. Nothing in Fluint knows rain, people or asteroids.

| File | Shared values | What it does |
|---|---|---|
| `levels/world.level` | has the grid `ground`, `Height`, and the surface `land` | hills made by hand, and one object `sky` with the scripts below |
| `scripts/rain.script` | reads and adds to `Height`, adds to `Water` | drops fall on random cells and run downhill. A fast one takes soil along, a slow one leaves it. So valleys form, and rivers in them |
| `scripts/dry.script` | sets `Water` | what is wet dries slowly |
| `scripts/settlers.script` | reads `Height`, `Water`, `Burnt`; adds to `Road` | looks at a few random places in every beat. The best one that is flat, dry and near water gets a house, and a road to the nearest one |
| `scripts/house.script`, in `prefabs/house.prefab` | reads `Height`, `Water`, `Burnt` | takes its house away when it is flooded, burnt, or the ground has gone from under it |
| `scripts/asteroids.script` | | a brush: one falls where it is held |
| `scripts/asteroid.script`, in `prefabs/asteroid.prefab` | reads and adds to `Height`, sets `Burnt` | falls, and where it hits, there is a crater with a rim |
| `materials/land.json` with `scripts/land.script` | reads `Height`, `Water`, `Road`, `Burnt` | sand, grass, rock and snow by height and slope; wet, worn or burnt on top |

`rain` does not know that there are people, and `settlers` does not know that there is rain. Take one of them away, and the others go on.
