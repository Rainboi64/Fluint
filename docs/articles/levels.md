# The level core

The part of Fluint that knows what a level is and how to change it. It has no window: the console, AI agents and (later) the editor's user interface all use it the same way.

## Try it

```
cd output/debug/AnyCPU
mkdir -p projects && cp ../../../samples/levels/two-rooms.json projects/
dotnet Fluint.SDK.dll --rebuild
```

```
level-new
level-run two-rooms.json
level-picture top --section 1.5
level-edit {"op": "create_box", "name": "crate", "min": [1,0,1], "max": [2,1,2], "material": "wood"}
level-history undo
level-save two-rooms
level-export glb
```

`--project <folder>` chooses another project folder. Commands cannot read or write files outside of it; see [Project files](project-files.md). `level-operations` lists what `level-edit` accepts, `level-operations create_room subtract` explains these two with their defaults, `level-operations all` everything.

![Plan of the sample level](../../samples/levels/pictures/plan.png)

## Conventions

1 unit is 1 metre. Right-handed: x points east, y up, z south, so "forwards" is -z (north). Angles are in degrees, counter-clockwise when the axis points at you. glTF uses the same axes, so nothing is turned on export.

## Short answers

An agent reads every character of an answer, so the commands say little unless asked.

- `level-edit` and `level-run` answer with counts and with the names and ids of what was created, changed or deleted. What is in a new group is only counted. `--details` gives the full objects.
- `level-edit --label "front door"` names the undo step.
- `level-describe` gives a summary. `--problems`, `--group`, `--name "*.door"` and `--kind entity` list the objects that fit, one line each; names of objects give everything about those; `--full` everything about all.
- Positions and sizes in answers are rounded to 0.1 mm. Files and exports keep the exact numbers.

## Holes

`subtract` leaves a real hole: a wall with a door and two windows is one object with its old name. Only when a cut really separates it does it become several, called `wall`, `wall.part-2` and so on, with a warning.

How it works, in `SolidSubtractor`:

1. The planes of the cutting shape saw the solid into pieces. Each piece is outside of the shape or inside.
2. The surface of the result is the old surface outside, plus the sides of the shape where they were inside the solid, turned around.
3. Pieces of the same face are put back together: an edge that two of them share cancels out. So a face that was not touched stays as it was, with its id and texture.
4. A face can now have a hole, but a face is one closed outline. So the outline gets a **bridge**: it goes in to the hole, around it and back along the same line. `Solid.Loops` takes a face apart into its outline and holes again, `SolidTopology` does not count bridges as edges and pictures do not draw them.
5. The result is checked: closed, no new problems, and the volume that is missing is the volume that was cut.

It refuses with `cannot_cut`, and changes nothing, when parts would hang together only by a line or a point, when the solid goes through itself, when a face is strongly bent, or when the check in step 5 fails. For a bent face, `triangulate_faces` first helps. Nothing is cut a little wrong.

## Outlines

`create_prism` makes a block from an outline of any shape, and `subtract` takes the same outline for a hole:

```json
{"op": "create_prism", "points": [[0,0,0], [4,0,0], [4,0,2], [2,0,2], [2,0,4], [0,0,4]], "by": [0,3,0]}
{"op": "subtract", "objects": ["wall"], "points": [[1,1,0], [2,1,0], [2,2,0], [1,2,0]], "by": [0,0,-0.5]}
```

`points` are the corners in order, in one plane that may be a wall or a slope, and `by` is how far and where to it is pulled. They are taken as they are, without the
grid. A curve is many short lines. Both refuse an outline that crosses itself, has no area or does not lie in one plane.

With `corners` the points are only a rectangle, and the outline is an even shape that fills it, with one side along the line from the first point to the second:

```json
{"op": "create_prism", "points": [[0,0,0], [4,0,0], [4,0,-3], [0,0,-3]], "by": [0,2,0], "corners": 6}
```

3 to 128 are polygons, and 4 is the rectangle itself. 1 is an ellipse of 64 lines, 2 a lens of 48. `EvenOutline` calculates them.

For a hole the outline is cut into convex parts, because step 1 above needs planes that bound one. The parts leave no trace: the hole has one wall for each line and one floor.

### Turned around an axis, or pulled along a line

`spin` turns an outline around an axis, `follow` pulls one along a line:

```json
{"op": "spin", "points": [[0,0,0], [1,0,0], [0.5,2,0], [0,2,0]], "from": [0,0,0], "to": [0,1,0], "steps": 32}
{"op": "spin", "object": "beam", "face": 5, "from": [2,0,0], "to": [2,1,0], "angle": 90}
{"op": "follow", "radius": 0.1, "path": [[0,1,0], [3,1,0], [3,1,2], [3,3,2]]}
{"op": "follow", "points": [[0,0,0], [0.2,0,0], [0.2,0.3,0], [0,0.3,0]], "path": [[0,3,0], [4,3,0], [4,3,4], [0,3,4]], "closed": true}
```

Both take `points`, or a face of a block with `object` and `face`. The face keeps its holes and its material, and the block it belongs to stays as it is.
What comes out is a new closed block.

- **`spin`**: the axis goes through `from` and `to`. It lies in the plane of the outline and may touch it, but not go through it. A side on the axis disappears: a
  vase has a proper bottom, a cone one point. What is square to the axis stays one flat face. `angle` is 360 at first; from `from` to `to` it turns like a screw
  that goes in. `steps` is about one for every 15 degrees when nobody says it.
- **`follow`**: with a `radius` it is a pipe with `sides` sides, and only the line is needed. An outline is put upright at the beginning of the line: what was up
  when it was drawn is up on every level piece. `stay` leaves it where it is, as for a face that is pulled out. `on` says which of its points runs on the line,
  `scale` how large it is. A bend is many short pieces.

Corners are cut halfway between both directions, so all sides are flat, and nothing twists. That is also the limit: a piece must be longer than what both of its corners take
away. Otherwise `follow` refuses and says what would fit. It also refuses a line that turns straight back or whose sides would touch each other, and a closed line in space
that would bring the outline back turned to where it began.

## Dividing

`divide` puts a grid of corners on the surface of a solid. The shape stays as it is, and so does the number of objects; `clip` is for cutting a solid into several.

```json
[{"op": "create_box", "min": [0,0,0], "max": [4,2,1]},
 {"op": "divide", "objects": ["@created"], "parts": [4,1,2]}]
```

`parts` is one number for all directions or three for the x, y and z axis of the object, each 1 to 32. The lines are at even distances from one end of the solid to the other.
`along` gives three other directions, for a block on a slope.

`SolidDivider` goes through the planes one after the other. An edge that a plane crosses gets one new corner, and both faces beside it use the same one, so the solid stays closed.
Faces keep their id for the first piece, and all pieces their material and texture settings. It refuses parts thinner than 1 mm and more than 50 000 faces.

`@created` works in every operation: it stands for what the steps before in the same list have made, whatever names that got.

## Bent faces

A face stays the one face that was made, whatever its number of corners, also when a corner is moved out of its plane. That is not a problem and nothing reports it as one. A bent face is drawn with a crease: `ISolidTriangulator` decides where, and drawing, measuring and exporting all ask it, so the crease is in the same place everywhere.

- OBJ keeps every face as it is, bent or concave. A program that reads it may put the crease elsewhere. The only faces that are cut are those with a hole in them, such as a wall around a window, because the format has no way to write a hole; `level-export` says how many.
- glTF (`glb`, `gltf`) can hold nothing but triangles, so it gets the ones that Fluint draws.
- `level-export obj --triangulate` cuts everything, for a program that wants triangles. The level stays as it is.
- `{"op": "triangulate_faces", "object": "floor", "faces": "up"}` cuts faces in the level itself, all of them without `faces`. The first triangle keeps the id of the face, and all keep its material and texture settings. On a strongly bent face the texture can shift, because each triangle now looks in its own direction.

`move_elements`, `rotate_elements`, `scale_elements`, `extrude_faces` and `inset_faces` refuse what would collapse a solid, let it cross or touch itself or turn it inside out. In the map editor a person does the same with the mouse; see [Edit mode](edit-mode.md).

`{"op": "round_edges", "object": "table", "faces": "up", "size": 0.05, "steps": 6}` rounds the rim of a table; `edges` names single edges, without both it is every edge, and with `steps` 1 it is a bevel. See [Round edges](edit-mode.md#round-edges).

`SolidReport.IsPlanar` says whether all faces are flat, for calculations that need to know.

## Checking a level

`level-check` looks at the whole level. `level-check --explain` prints the rules with their limits; `--set door.min_width=0.8` changes a limit for one check, `--rules overlap door` chooses rules, `--objects kitchen` keeps what concerns the kitchen. Hidden objects are left out.

| Rule | Reports | Limits | Does not notice |
|---|---|---|---|
| `overlap` | solids that share space, by exact volume; contact is fine | `volume` 0.0001 m³ | solids with an open surface; a solid that overlaps itself |
| `floating` | solids that nothing connects to the ground, together with what they touch | `gap` 0.01 m, `ground` the lowest point of the level | whether it would stay up; loose pieces inside one solid |
| `duplicate` | the same box and volume, or the same entity class, in the same place | `distance` 0.001 m | copies that were changed a little |
| `door` | doorways that are too narrow or too low, or with too little free width in or in front of them | `min_width` 0.7 m, `min_height` 1.9 m, `clearance` 0.5 m | arches; openings without a floor beside them, closed completely, deeper than 1 m, lower than 1.2 m or narrower than 0.4 m; obstacles below 0.4 m |
| `stairs` | flights of three or more equal steps that are too steep or have too little space above | `max_rise` 0.22 m, `min_run` 0.2 m, `min_headroom` 2 m | ramps; unequal steps; the step from the floor to the first one; where the stairs lead |
| `entity` | entities inside a solid | `depth` 0.01 m | whether there is enough room around them; solids with a class, such as triggers, are allowed |
| `geometry` | holes in the surface, faces that look inwards or cross themselves | none | faces of one solid that go through each other |
| `living` | [living things](living-things.md) that cannot grow, and changes by hand whose piece is gone | none | |
| `prefab` | copies of [prefabs](prefabs.md) that cannot be shown | none | |
| `material` | [materials](materials.md) in use whose file is damaged or has a mistake | none | a material without a file, because it needs none |

The limits are what is comfortable for a person, not a building code. The door and stairs rules recognise shapes, so an unusual one can be missed. "Nothing found" means that these rules found nothing.

## Colours

A material has the colour its name suggests: `grass` is green, `dark_oak` a dark brown. A name without a known word gets a colour calculated from its letters. Either way it depends on the name alone, so it never changes because something else was added. `{"op": "set_material_color", "material": "grass", "color": "#6fa03f"}` chooses one; it is saved with the level, can be undone and is exported to glTF and OBJ.

To share a colour between levels, give the material a file: see [Materials](materials.md).

## Images on faces

A [material](materials.md#images) can have an image. Each face says how it lies there; nothing said means:

- It is fixed to the **world**, along the nearest axes. So walls side by side continue the pattern, and a block that is moved slides under it. On floors, up in the image is north.
- On a slope it is stretched a little, so that it still meets the walls beside it. `"align": "face"` measures along the slope instead.
- A bent face has one direction for all its triangles, so the image has no crack.

| Operation | |
|---|---|
| `move_image` | to the right and up, in metres, as seen from the front |
| `turn_image` | counter-clockwise, around the middle of all faces meant |
| `scale_image` | larger or smaller, from the same middle. `[-1, 1]` mirrors it |
| `fit_image` | just as large as the face, or `across` and `up` times. Each face for itself |
| `set_uv` | sets the values directly, and whether the image is fixed to the `world` or the `object` |

```
{"op": "fit_image", "objects": ["sign"], "faces": "south"}
{"op": "scale_image", "objects": ["shell"], "faces": [3, 5], "factor": [2, 2]}
```

An image that is fixed to the object moves, turns and stretches with it. `fit_image` fixes it, so that it still fits afterwards. When only `space` is changed with `set_uv`, the image stays where it is. In a prefab "the world" is that of the prefab, so every copy looks the same.

`scale` counts in the size that the material gives its image, and `offset` in metres of the image in that size. So a level does not have to change when the size in the material does.

A person finds the same in Details, for the faces picked in [Edit mode](edit-mode.md).

## Building blocks

`Fluint.Levels.Blocks` adds `create_door`, `create_window`, `create_gable_roof`, `create_railing` and `create_spiral_stairs`. Each makes a named group. A door or window is moved to the middle of the wall it is put into, which may run in any direction, and is refused where it does not fit.

It is also the example for extending the editor. The module refers to `Fluint.Layer` only and has no list of its operations anywhere: that the DLL is there is enough. An operation can use others:

```csharp
context.Do("subtract", new { Objects = new[] { "house.south" }, Min = low, Max = high });
```

A whole number that says how many there are of something, such as the sides of a cylinder, gets `[Count(3, 128)]`. When the shape is drawn with the mouse, N and scrolling then change it.

`Do` finds the operation by name, whichever module it is from, and everything becomes one undo step. If any part fails, nothing was changed. Start reading with `CreateDoor.cs`.

## The parts

| Contract (`Fluint.Layer`) | Lifetime | Implemented in | Who replaces or extends it |
|---|---|---|---|
| `ILevelEditor` | singleton | `Fluint.Levels.Editor` | replace, to change how edits, transactions and undo work |
| `ILevelDocuments` | singleton | `Fluint.Levels.Editor` | replace |
| `IGrower`, `ISurfaces`, `IStrokes` | singleton | `Fluint.Growing` | replace; see [Living things](living-things.md) and [The brush](brush.md) |
| `IViewLook` | instanced | `Fluint.Levels.Looks`, and Materials in `Fluint.Editor.Map` | **add your own**: a new [look](view-looks.md) for the views |
| `IPrefabs` | singleton | `Fluint.Levels.Editor` | replace; see [Prefabs](prefabs.md) |
| `IMaterials` | singleton | `Fluint.Levels.Editor` | replace; see [Materials](materials.md) |
| `ILevelLinks` | singleton | `Fluint.Levels.Editor` | replace |
| `ILevelOperation` | instanced | `Fluint.Levels.Operations` | **add your own**: a new operation appears in `level-edit` by itself |
| | | `Fluint.Levels.Blocks` | doors, windows, roofs, railings, spiral stairs |
| `ISolidSplitter`, `ISolidSubtractor` | singleton | `Fluint.Levels.Operations` | replace, for a better cutting algorithm |
| `ISolidTriangulator` | singleton | `Fluint.Levels.Queries` | replace |
| `ILevelQueries` | singleton | `Fluint.Levels.Queries` | replace |
| `IMaterialPalette` | singleton | `Fluint.Levels.Queries` | replace, to guess other colours |
| `IMaterialImages` | singleton | `Fluint.Levels.Rendering` | replace, for images that come from somewhere else than a file |
| `ILevelChecker` | singleton | `Fluint.Levels.Checks` | replace |
| `ILevelRule` | instanced | `Fluint.Levels.Checks` | **add your own**: a new rule appears in `level-check` |
| `ILevelExport` | singleton | `Fluint.Levels.Export` | replace |
| `ILevelExporter` | instanced | `Fluint.Levels.Export` | **add your own**: a new format appears in `level-export` |
| `ILevelViewRenderer` | singleton | `Fluint.Levels.Rendering` | replace |
| `ILevelRunner`, `IMachines`, `ILooseThings` | singleton | `Fluint.Machines.*` | replace; see [Machines](machines.md) and [Loose things](loose-things.md) |
| `ILevelScripts` | singleton | `Fluint.Scripts.Engine` | replace; see [Scripts](scripts.md#on-objects-and-in-prefabs) |
| `ICommand` | instanced | `Fluint.Levels.Commands` | add your own |
| `IVirtualFileSystem` | singleton | `Fluint.VirtualFileSystem.Base` | replace, to keep projects in another way |
| `ILevelFileStore` | host instance | `Fluint.Storage` | the program that hosts the modules; only reads old files |

No module refers to another one, and none keeps state: documents, sessions and undo histories are plain data that the host holds. That is why all modules can be replaced while a level is open.

The documentation of `ILevelOperation` has a complete operation to copy. `tests/Fluint.Levels.Tests.Extension` is a module that adds an operation, an exporter, a rule and a part of materials.

## What belongs into Fluint.Layer

The question is: *would two implementations that differ here corrupt documents or confuse callers?*

- **Stays**: `Solid`, `SolidTopology` (what "neighbour" and "closed" mean), `TextureMapping.Project` (what the stored numbers mean), `LevelJson` (the file and request format), and the parts of `PolygonMath` with one right answer, such as an area or a normal.
- **In modules**: triangulation, cutting, validation, comparing, path rules, every operation. There are several good ways to do these.

## Level files

A level is a text file, `levels/<name>.level`. The first line is about the file, and then there is one line of JSON for each object with all of its components:

```
{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}
{"id":"ead488b70676c6f8-1","fluint.name":{"value":"lamps"},"fluint.group":{}}
{"id":"ead488b70676c6f8-2","fluint.name":{"value":"lamp"},"fluint.entity":{"class_name":"light","properties":{"intensity":5}},"fluint.member":{"group":"ead488b70676c6f8-1"},"fluint.transform":{"position":[2,2.4,3],"rotation":[0,0,0,1]}}
```

- Objects are sorted by id, and in a line the name comes first and the other components follow in the order of the alphabet. So a moved door is one changed line in Git, and saving an unchanged level gives the same bytes.
- It is UTF-8 with `\n` on every system. Reading also accepts the line ends of Windows and objects in another order, as a merge may leave them.
- [Shared values, their grids and their cells](shared-values.md#in-the-file-of-a-level) are lines too, but no objects.
- Components that this version does not know are kept as they are.
- A damaged file is refused with the line and the reason, and so is one with an unresolved merge conflict. Nothing is guessed.

`LevelDocuments` does this, in a module, with the text itself in `LevelText`.

A copy of a [prefab](prefabs.md) is one line too, with the path of the prefab.

**When the file changes while the level is open**, for example by a Git checkout, saving refuses. `level-save --overwrite` replaces the file, `level-open <name> --reload` reads it again and loses unsaved changes. In the map editor, "Save as" with the same name replaces it, and opening it again reads it. The content is compared and not the time, so going to another branch and back is no change.

**Files of older versions** (`.fluint`, an SQLite database) can be opened. Saving such a level writes `levels/<name>.level` and leaves the old file as it was.
