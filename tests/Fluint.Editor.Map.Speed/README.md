# Fluint.Editor.Map.Speed

Measures how fast the views of the map editor are, and takes pictures of them to compare. A console program and not a test
project, because it needs a graphics card and the main thread; so it is not in `Fluint.sln`. No window opens that anybody sees.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --scene forest --pieces 100000
```

| | |
|---|---|
| first word | `Metal`, `GL33` or `VK` |
| `--scene` | `forest`: living things. `copies`: copies of prefabs, each of seven blocks. `blocks`: blocks by hand |
| `--pieces N` | how many pieces in all. The limits of Fluint do not count here |
| `--each N` | pieces in one living thing, 1000 unless said |
| `--forms N` | how many different living things or prefabs, 8 unless said. As many as there are things: nothing can be shared |
| `--frames N` | how many frames per line, 40 unless said |
| `--save path` | also four pictures: `path-overview.png`, `path-inside.png`, `path-top.png` and `path-front.png` |
| `--look name` | what all views are drawn as. Otherwise 3D has the materials and the flat views all edges |

Every line is the middle value of its frames at 3200 x 1800 pixels: the time of the processor, the time of the graphics card (only
Metal says it) and both together, from the start until the card is done. In the editor they overlap, so a frame takes about as long
as the longer one.

Pictures before and after a change:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --pictures before
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --pictures after
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- compare before after
```

They show the sample house, trees, copies (also mirrored ones), images on turned and stretched pieces, selections and single pieces
from all four views.

The [looks](../../docs/articles/view-looks.md): a picture of every look from all four views, and a table of how long each takes.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --looks pictures --project folder --level levels/house.level
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --looks pictures --level tests/Fluint.Editor.Map.Speed/levels/edges.json
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --times --project folder --level levels/house.level
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --white
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --tint <folder>
```

Lines and edges, always from the same places in `levels/edges.json`: round things, a gear, a railing, the horizon and flat views. And a slow turn, a twentieth of a degree from picture to picture, in which one sees
what flickers:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --edges folder --look sketch,lines,materials
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --turn folder --look sketch --frames 200
```

`--white` looks at a white block in the look Materials and says whether red, green and blue are the same on every side: Fluint's own light
has no colour.

`--tint` selects a round block and a wall, from near and from far, and says where the tint of the selection is missing or shines through a thin plate, in every look. With a folder it keeps a picture of each.

| | |
|---|---|
| `--project`, `--level` | a level in the folder of a project. A file ending in `.json` has operations instead, as for `level-edit`. `forest` is one of `--pieces`. Without a level: the sample house, and for `--times` that forest |
| `--look a,b` | only these |
| `--view 3d,front` | pictures of only these views |
| `--cut "y 1.5"` | pictures of the level cut at that height, `"-y 1.5"` with the other side cut away. With `--times` only `--cut`: all views are cut through the middle, and one more column says how long a picture takes while the plane moves |
| `--hidden` | pictures of Lines with hidden lines |
| `--select name` | pictures with this object selected |
| `--from x,y,z,x,y,z` | where the camera of the 3D view is, and what it looks at. Also with `--times`, for a level that one sees from the inside |

`levels/edges.json` has what is hard for lines: blocks that touch and are flat with each other, blocks that cut each other, a thin sheet
and rods, glass and something round. Run it on two backends and `compare` the folders.
`levels/round.json` has everything round next to something that is not: rounded blocks, a ball, a pill, a cylinder, a vase, a pipe, a
hexagon and a table top.

Materials that are [scripts](../../docs/articles/scripts.md): everything that a surface can use is calculated with the graphics card and in
.NET at the same 4096 points, and compared. Run it on every backend after a change of either compiler.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --surfaces
```

The samples of [materials that are scripts](../../docs/articles/materials.md#a-script-as-a-material) as pictures, and what 10 and 100 of them cost in a view:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --script-pictures <folder> --look materials,sketch
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --script-times
```

What a call costs while an agent [still writes it](../../docs/articles/chat.md), and how long a `level-check` and the copy it looks at take:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --writing --pieces 5000 --operations 25
```

A film of an agent that builds a house, with a stand-in that plays an answer at the pace of a real one. It needs `ffmpeg`. What is drawn over the
view, cursors for example, is in `film.json`, one line per picture:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --film folder
```

How long commands take, and for how long each keeps the main thread at once, so that no picture can be drawn. With an engine of 13 parts and 21 joints
(`levels/v-engine.json`), or with `--pieces` that many blocks. `--only check` measures only commands with this in their name. With `--draw` the level is drawn all the time meanwhile, and it says how long the pictures take:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --commands
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --commands --pieces 20000
```

[Machines](../../docs/articles/machines.md) that run: how long the machine takes for a picture, and how long the picture takes.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --machines --gears 100
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --machines --engines 200
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --machines --engines 1 --lamps 4
```

Free machines, which fall and roll as a whole, on a floor, with loose blocks in front of the first; and each step of any level, without drawing:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --free 10
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --free 1 --crates 50
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --steps --level samples/machines/cart-with-a-motor.json --seconds 11
```

`--project samples/machines` is for a level that needs the scripts and materials of a project. `--then` changes the level first, for example the speed of a motor. `--numbers` writes all digits of every joint and part after each step into a file. Two builds calculate the same when `cmp` finds no difference between their files:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --steps --level samples/machines/four-pistons.json --seconds 2 \
    --then '[{"op": "set_motor", "joint": "crank", "speed": 1200}]' --numbers after.txt
```

[Combining blocks](../../docs/articles/combine.md): how long holes, join, overlap and subtract take, each the middle of several times:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --solids --times-each 15
```

[Loose things](../../docs/articles/loose-things.md): how long a step takes with blocks that fall into a heap. `--beside` is a file with operations for something that runs next to them, with `--project` a folder that has its scripts. With `--made`, a script makes the blocks when the level begins, and lets them fall:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --loose 1000 --made
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --loose 1000 --begin --most 5
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --loose 1000 --most 8 --beside samples/machines/engine.json
```

Pictures of a level that runs, exact steps of its own clock, however long each takes. `--level` is a file with operations as JSON:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --film-run folder --level level.json --seconds 10 --rate 30
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --film-hand folder        # a hand flings the crank of the sample engine and a crate
```

`--near 100` shows all of the level, and 160, unless said, is nearer: percent. With `--follow bed` the view goes along with the object of that name.

`--air arrows,colours,smoke` shows the air as the views of the editor do, one of them or more. Then it also says how long that took.

With `--project` a folder that has the scripts, prefabs and materials, and with `--hold scripts/plant.script` a script that is held as a brush and goes round over the level.

Somebody drives with the keyboard, and the camera goes along. The keys go through the editor as in a window, and the picture shows which ones the level hears. `--take` is the object that is taken over, `--keys` which key is held from which second to which. Without `--keys` it drives around the course of `samples/machines`, which is also a project with the materials and scripts. `--from` is where the camera is before, and what it looks at:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --film-keys folder --project samples/machines --level samples/machines/course.json --take "my bed" --seconds 30
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --film-keys folder --level samples/machines/crane.json --take boom --seconds 18 --keys "Space@0-3,Down@0.8-2,Up@4.5-6.3" --from "11,7,12,2,2.5,0"
```

`--hold "clouds@14-28,asteroids@44-52"` holds several, each from one second to another, and each goes from the west to the east. This is the film of `samples/world`:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --project samples/world --level levels/world.level --film-run folder --seconds 56 --rate 12 --hold "clouds@14-28,asteroids@44-52"
```

Pictures of what a person sees who keeps a run: before, playing, kept, undone, redone, opened again and playing again, with the time of each step and how many points of the picture have changed. A material that moves with time changes points too. It writes `levels/kept.level` into the project, so give it a copy:

```bash
cp -R samples/world /tmp/world
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --project /tmp/world --level levels/world.level --film-keep folder --seconds 40
```

`--make levels/new.level --level first.json --then second.json` makes a level as a person would: the first operations, a moment of Play, "Keep it like this", the second operations.

[Walking](../../docs/articles/moving-around.md#walking) through a large level: what the editor does in a frame before it draws.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --walk --pieces 100000
```

A [repeat](../../docs/articles/repeat.md) of 1000, beside as many objects of their own: at rest, selected, and while its numbers and its first change.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --repeats 1000
```

A [surface](../../docs/articles/shared-values.md#a-surface) of 1000 × 1000 cells: at rest, while one cell changes, and while all do.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --ground 1000
```

Objects with scripts, and copies of a prefab with one, while the level plays:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --scripts --objects 1000 --copies 100
```
