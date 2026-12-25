# Shared values and surfaces

A script can have variables that belong to the **level**. Every script that names `Water` means the same water. So rules meet that know nothing of each other: rain carves the ground, people settle where it is wet, and what hits the ground leaves a hole that the next rain flows into. Nobody joins these scripts by hand.

![A small island with hills](images/world-rest.png)

![The same after 47 seconds: rivers, houses with roads, and the first holes](images/world-running.png)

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

A script with shared values runs while the level plays. `script-start`, which runs a script into a level at rest, refuses it, and so does a living thing. When the grids or values of the level are changed while it plays, it stops.

In the [script panel](script-panel.md), Details of a variable has the tick "Shared in the level", and Details of the script the name of its grid.

## Several change the same value

1. Everybody sees what it was **before** the moment.
2. First everything is **set**, in the order of the scripts (see [Order](scripts.md#order)). The last one counts.
3. Then everything that was **added** is added up, on top of that.
4. Then the limits of the value count.

The result is the same on every number of cores. `rain` can add water while `dry` sets it to a little less than it was: both happen.

## Who does what

`script-values` lists every value with the scripts that read it, set it and add to it, and what does not fit together. Details shows the same: with nothing selected all values of the level, and for a selected object the ones that its scripts use. A click on a script opens it, and one on an object selects it. While the level plays, the values are there as they are now.

## Grids of different size

A script calculates in its own grid. What it reads from another one is what the cell has **in which the middle of its own cell lies**. A flat grid stands for every height. Outside there is the default.

A box that takes a cell (`get:Water` with a wire to `cell`) means a cell of the grid of the script. Only the grid with the same name can be written to. A script that has to write to two grids is two scripts.

## Empty cells

`every-cell` has an input `near`: the name of a variable of cells. Then it only runs for cells that have something of it (anything but 0), and for those beside one. Everything else is skipped many cells at a time.

## A surface

A surface is an object: a smooth ground over a flat grid, in every cell as high as a value says, in metres above the grid. `Height` is only a name. Snow, lava or a wave are the same thing with another one, and several can lie over each other.

- Things stand on it, copies are placed on it, brushes paint on it, and [loose things](loose-things.md) fall on it and roll down. In a script, `ground-below` says where it is.
- Its material can be a script. `get:Water` in a [script that is a material](materials.md#a-script-as-a-material) is the water at the point that is drawn, smooth between the cells. On any other object it can read only values that the level has one of, such as `Sea`; of one that is in every cell it gets the default.
- Only tiles of 64 × 64 cells in which something has changed are sent to the graphics card and to the calculation of collisions.
- It can have scripts and be given a material and a class like other objects. It cannot be moved, turned or put into a prefab: its place is that of its grid, which `set_grid` moves. What is in the cells then stays where it is in the level.
- It has no underside and no sides. A flat view shows its border.
- An export has it as a mesh with at most 512 squares a side and with the plain colour of its material. The answer says so.

### By hand

`shape_surface` raises, lowers, smooths or flattens, and so does the tool **Sculpt** (`T`): hold the button down on a surface, and it goes on for as long as you hold it. **Shift** turns raising into lowering and back, **scrolling** changes the size, **Escape** gives it up. How it works and how strongly is in Details. One stroke is one undo step.

What a person does that way is **a layer of differences on top**. What scripts make of the ground stays under it, and both are saved apart: `clear_shaping` takes the layer away.

While the level plays, the layer can be changed too, and the rain flows into the new valley at once. It stays when the level stops, because a person did it.

## Play, Stop, and keeping it

Playing changes nothing in the level, and Stop puts it back. `machine-keep`, or "Keep it like this" beside Stop, writes what is there now into it, as one undo step. **Afterwards the level looks as it did a moment ago:**

| | |
|---|---|
| All shared values | with their grids. Only tiles that are not the default are in the file, packed, one line for each |
| Loose things | stay where they lie |
| Copies that scripts have made | stay linked copies of their [prefab](prefabs.md), called `house-1`, `house-2` and so on |
| Blocks that scripts have made | become blocks with their material and class, called after the box that made them |
| Copies that fell apart | their pieces become blocks that lie where they lay, in one group with the name of the copy. The copy is gone, and its scripts with it |
| What scripts have made loose | is marked loose. The marks of things of the level stay as they were |
| Things of the level | what scripts have moved, painted, given another class or removed is so in the level too |

What one script has made is in one group with the name of the script. When you play and keep once more, what is new comes into the same group.

Before you click, the button says how much it is: "Keep it like this: 71 things, 5 values".

### Only a part of it

```
machine-keep --only things                      no values
machine-keep --only values                      no things
machine-keep --objects settlers                 only what this script has made
machine-keep --objects house stone              copies of this prefab, and this object of the level
machine-keep --values Height Water              only these values
```

Everything else goes back, as with Stop. In `level-edit` the same is `keep_things` and `keep_values`. They do not end the run.

### What is not kept

- **What joints move** goes back, except a [free machine](machines.md#free-machines), which stays where it is as a whole. Where a joint stands is not a part of the level.
- **Variables of a single object.** What is kept has its settings and begins again with fresh variables. Nothing hidden is stored that you could not see. What has to last belongs into a shared value.
- **Single parts of a whole copy.** A copy that has not fallen apart is always as its prefab says, so a door that a script has opened halfway is closed again. The answer to `machine-keep` names such copies. Use `detach_copy` before you play to keep them part by part. When everything in a copy has moved together, the copy is where its parts are.

### When you play again

Kept things are normal things. Scripts in kept copies run, and scripts find them as they find everything else. So a script that looks around first, like the settlers below, goes on where it was. **A script that makes something on `start` makes it once more**: remove the script after keeping, or let it look at a shared value first.

### Very much at once

5000 copies take well under a second. One edit of a guest in a [shared level](multiplayer.md) can have at most 9000 things, 2000 of them new blocks. When it would be more, nothing is written, the run stays as it is, and the message says so: keep a part of it by name, or let the host do it.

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
| `levels/world.level` | has the grid `ground`, `Height`, and the surface `land` | an island that `hills` has made, and one object `sky` with the scripts below |
| `scripts/hills.script` | sets `Height` | makes the island out of noise. It ran once and was kept, and is in no level any more |
| `scripts/rain.script` | reads `Rain`, `Sea`; reads and adds to `Height` and `Water` | drops fall on random cells and run downhill. A fast one takes soil along, a slow one leaves it. So valleys form, and rivers in them |
| `scripts/clouds.script` | adds to `Rain` | a brush: it rains more where it is held |
| `scripts/dry.script` | sets `Water`, takes from `Rain` and `Burnt` | what is wet dries slowly, clouds go away, and what was burnt grows over |
| `scripts/slide.script` | reads and adds to `Height` | ground that is too steep slides |
| `scripts/settlers.script` | reads `Height`, `Water`, `Burnt`, `Sea`; sets `Road` | looks at a few random places in every beat. The best one that is flat, dry and near water gets a house, and a road to the nearest one |
| `scripts/house.script`, in `prefabs/house.prefab` | reads `Height`, `Water`, `Burnt` | takes its house away when it is flooded, burnt, or the ground has gone from under it. When something hits near it, or hits it hard, the house falls apart: walls, roof and door fly away and lie there for a while |
| `scripts/asteroids.script` | | a brush: one falls where it is held |
| `scripts/asteroid.script`, in `prefabs/asteroid.prefab` | reads and adds to `Height`, adds to `Burnt`, sets `Water` | falls, and where it hits, there is a crater with a rim. It tells everybody `hit`, how large and where, and throws hot stones |
| `scripts/cools.script`, in `prefabs/stone.prefab` | | a [loose](loose-things.md#together-with-scripts) stone that glows, goes dark and is gone after a while |
| `materials/land.script` | reads `Height`, `Water`, `Road`, `Burnt`, `Sea` | sand, grass, rock and snow by height and slope; wet, worn or burnt on top |

`rain` does not know that there are people, and `settlers` does not know that there is rain. Take one of them away, and the others go on. Open `levels/world.level`, press Play, and hold the brush (`P`) with `clouds` or `asteroids` over the land.

## Speed

One beat for **1000 × 1000 cells** with numbers, in milliseconds, on a Mac with 10 cores. "All cores" are 4, because tests get no more. `FLUINT_SPEED=1 fluint-queue --alone dotnet test tests/Fluint.Scripts.Tests -c Release --filter SharedValues` measures again.

| | 1 core | all cores |
|---|---|---|
| one script that adds to a value | 2.9 | 2.2 |
| one that sets a value from itself | 3.2 | 1.8 |
| one that adds by chance | 3.7 | 2.9 |
| one that looks at the cells beside | 26 | 6.7 |
| one that asks before it adds | 2.2 | 1.0 |
| all five, which change the same two values | 35 | 12.5 |

A surface of as many cells at 3200 × 1800 pixels, from the start of a picture until the graphics card is done: 4 to 5 ms at rest while the camera moves, 5 to 8 ms while one cell changes, and 8 to 13 ms while every cell does. The first picture takes 0.8 s. `tests/Fluint.Editor.Map.Speed -- Metal --ground 1000` measures it.

A level without shared values pays nothing for them.

## Parts

| In `Fluint.Layer` | |
|---|---|
| `LevelValues`, in `LevelDocument.Values` | what there is now, at rest and while the level plays: `FieldOf`, `ValueOf`, `SurfaceOf` |
| `HeightField` | the form of a surface: height, slope, what is under a point, rays |
| `SharedValue`, `HeightSurface` and the other components | what is in the file of the level |
| `ILevelScripts.ValuesOf` | who reads and changes each value |
| `ILevelDetails` | lets any module show something in Details when nothing is selected |

The rules for several changes are in `SharedHub` in `Fluint.Scripts.Engine`.

## What it does not do yet

- A function that is called from another script cannot use the shared variables of its own script.
- A script can write to one grid only.
- A large surface is drawn with all its cells also when it is far away.
