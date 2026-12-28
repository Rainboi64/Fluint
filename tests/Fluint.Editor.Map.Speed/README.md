# Fluint.Editor.Map.Speed

Measures how fast the views of the map editor are, and takes pictures of them to compare. A console program and not a test
project, because it needs a graphics card and the main thread; so it is not in `Fluint.sln`. No window opens that anybody sees.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --scene forest --pieces 100000
```

| | |
|---|---|
| first word | `Metal`, `GL33` or `VK` |
| `--scene` | `forest`: copies of prefabs with a thousand small blocks each. `copies`: the same with seven. `blocks`: blocks by hand |
| `--pieces N` | how many pieces in all. The limits of Fluint do not count here |
| `--each N` | pieces in one tree of the forest, 1000 unless said |
| `--forms N` | how many different prefabs, 8 unless said. As many as there are things: nothing can be shared |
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

They show the sample house, ground, copies (also mirrored ones), images on turned and stretched pieces, and selections from all four
views.

The [looks](../../docs/articles/view-looks.md): a picture of every look from all four views, and a table of how long each takes.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --looks pictures --project folder --level levels/house.level
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --looks pictures --level tests/Fluint.Editor.Map.Speed/levels/edges.json
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --times --project folder --level levels/house.level
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --white
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --tint <folder>
```

[Light from wall to wall](../../docs/articles/view-looks.md#the-light): whether it is right, on a real graphics card. Each check says what it has measured, `ok` or `WRONG`, and the program ends with 1 when one is wrong. Run them on all
three backends after a change of `FaceLight`, `SolidTree` or their shaders:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --light room,open,black,new,grows,parts,moves,dropped
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --light walls10
~/.local/bin/fluint-queue --alone dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --light slow
```

| | |
|---|---|
| `room`, `open` | a room with lamps, closed and without one wall. How much light is on its walls is also calculated without any ray, and in the closed one by hand |
| `black` | black walls add nothing to the light of the lamps |
| `walls10`, `walls15`, `walls20` | dark rooms beside sunlit ones, with walls of so many centimetres, turned and with a roof: no light comes through. Several minutes each |
| `new`, `grows`, `moves` | films of a new block, a level that gets large and a block that moves: nothing goes black, flickers or loses its light |
| `parts` | open groups, cuts and hidden parts: no light is lost |
| `dropped` | a card that drops a part of the work without a word: it is done again, and the light is the same |
| `slow` | a card ten times slower: frames stay short. It measures times, so nothing else may run |

`--films folder` keeps the pictures of the films.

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
| `--from x,y,z,x,y,z` | where the camera of the 3D view is, and what it looks at. A seventh number is its angle of view, 50 degrees unless said. Also with `--times`, for a level that one sees from the inside |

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

What it costs a frame that [unsaved work is kept](../../docs/articles/unsaved-work.md), with a change every 2.5 seconds. `--rehearsed` leaves out what compiling the code for the first time takes:

```
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --kept --pieces 20000 --rehearsed
```

What the [notes on problems](../../docs/articles/problems.md) cost: all rules on a whole level, reading it in pictures, and a change of one object. It waits like a person does, so it takes about a minute:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --notes --pieces 20000
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --notes --project <a copy of samples/start/sponza> --level levels/sponza.level
```

A film of an agent that builds a house, with a stand-in that plays an answer at the pace of a real one. It needs `ffmpeg`. What is drawn over the
view, cursors for example, is in `film.json`, one line per picture:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --film folder
```

How long commands take, and for how long each keeps the main thread at once, so that no picture can be drawn. `--only check` measures only commands
with this in their name. With `--draw` the level is drawn all the time meanwhile, and it says how long the pictures take:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --commands --pieces 20000
```

[Combining blocks](../../docs/articles/combine.md): how long holes, join, overlap and subtract take, each the middle of several times:

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --solids --times-each 15
```

[Walking](../../docs/articles/moving-around.md#walking) through a large level: what the editor does in a frame before it draws.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --walk --pieces 100000
```

A [repeat](../../docs/articles/repeat.md) of 1000, beside as many objects of their own: at rest, selected, and while its numbers and its first change.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --repeats 1000
```

[Ground](../../docs/articles/ground.md) of 1000 × 1000 cells: at rest, while a small place is shaped, and while all of it is.

```bash
dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --ground 1000
```
