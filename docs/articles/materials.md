# Materials

A material is a file of the project, `materials/wood.material`, that all levels share. Change it once, and every face made of it changes, in every open level.

```json
{
  "fluint_material": 1,
  "surface": {
    "image": "textures/wood.png",
    "color": "#a9774a",
    "width": 2,
    "height": 2
  },
  "fire": {
    "burns": 0.7,
    "seconds": 3
  }
}
```

- `fluint_material` is the version of the form.
- `surface` is what Fluint itself knows: an image, a colour, how many metres of a wall the image covers, and how the material reflects light. See [Images](#images) and [How it reflects light](#how-it-reflects-light).
- Every other group is a **part** that a module has added.

## From a name to a file

A face holds a name, as it always did. The name leads to exactly one file:

| Name on the face | File |
|---|---|
| `wood` | `materials/wood.material` |
| `roof/tiles` | `materials/roof/tiles.material` |

| `rust` | or `materials/rust.script`, see [A script as a material](#a-script-as-a-material) |

A `.material` file outside of `materials/` is not used. A name without a file is fine: most levels have no such files and stay valid without being changed. The same goes for a name that cannot be the name of a file, such as `what?`.

A face is shown in the first of these that there is:

1. the colour set inside the level (`set_material_color`),
2. the colour that a [prefab](prefabs.md) in the level brings along,
3. the colour in the file,
4. the colour that the name suggests, see [Colours](levels.md#colours).

`materials-from-level` turns the colours that are set in a level into files. The level looks the same afterwards. A file that exists is never changed: when its colour differs, the level keeps its own and the answer says so. It is one undo step in the level, and one of materials (`material-undo`) for the files.

## Images

A face whose material has an image shows it, repeated every `width` × `height` metres (1 × 1 when nothing is said), in the 3D view, in `level-picture` and in exports. PNG and JPEG work. `samples/materials` has bricks, planks and grass to try: copy its two folders into a project. `tools/make-sample-textures.py` drew them.

**Colour and image.** With an image, a chosen colour is its **tint**: the two are multiplied, so white, or no colour at all, leaves the image as it is. The order is the same as above, the level before the prefab before the file, but without the last step: a colour that only the name suggests never tints. That colour is shown as long as the image is being read, and when it cannot be read. A material without an image looks as it always did.

`materials-from-level` writes colours into files. Add an image to such a file and it is tinted; `material-set wood surface.color=` takes the colour away.

**Where it lies** is said by each face, see [Images on faces](levels.md#images-on-faces).

**When the file changes**, the image does too, within about a second. A damaged, missing or far too large one leaves the colour, with a sentence in the line at the bottom and in `level-check`. Files are read in the background; a view never waits.

**Limits**, all in `MaterialImages`:

| | |
|---|---|
| Refused | files over 64 MB, and images over 8192 × 8192 pixels, whatever shape. The size is read from the start of the file, before memory is taken |
| Made smaller, with a note | images with a side over 2048 pixels |
| All images together | 256 MB. When there are more, large ones are made smaller, down to 128 pixels, and read again when there is room |
| On the graphics card | only what the open level shows, at most 8 MB of new images in one frame |

Transparent parts of an image are painted white. `transparency` is for the whole material.

**For modules:** ask `IMaterialImages` for the image of a material and never read the file. `Find` answers at once and may say "not yet", `Load` waits, `Version` tells when to ask again. An image could then also be calculated, by another implementation of the contract.

## How it reflects light

The look [Render](view-looks.md#the-light) and exports use these, all in `surface`:

| Value | Limits | When nothing is said | |
|---|---|---|---|
| `roughness` | 0 to 1 | 1 | 0 mirrors, 1 is dull like plaster |
| `metalness` | 0 to 1 | 0 | 1 is bare metal: it mirrors in its own colour. Values between are for dust or rust on metal |
| `normal` | a PNG or JPEG file | | an image of the bumps (a normal map, green up, as in glTF). It covers the same `width` × `height` as `image` |
| `glow` | 0 to 100 | 0 | how much light the colour itself gives off. 1 is as bright as white paper in the sun. It does not light other things |
| `transparency` | 0 to 1 | 0 | 0 cannot be looked through, 1 shows only reflections |

What says nothing is rough and no metal, so levels and materials from before look like plaster, not like plastic.

`samples/materials` has ready ones: `steel`, `brass`, `glass` and `wood`. Copy those you want into the `materials` folder of a project.

**A name alone never makes metal.** `steel` without a file is a grey colour, as it has always been. That it reflects is said in one place only, the file. Otherwise a level would look different because of a word in it, and nobody could see why or change it.

## A script as a material

A material can be calculated instead of being an image: a [script](scripts.md) whose end is the box `surface`. Put it into `materials/`, and it is a material like every other one. It can be chosen, painted, checked and exported, and shows up in the Materials panel.

| | |
|---|---|
| ![Rusty steel](images/script-materials/rusty-steel.png) `rusty steel` | ![Boards](images/script-materials/wooden-floor.png) `wooden floor` |
| ![Moss on what faces up](images/script-materials/mossy-stone.png) `mossy stone` | ![Water](images/script-materials/water.png) `water`, which moves |

All four are in `samples/materials/materials`, are made of boxes only, and use no image. Fluint itself knows nothing about rust or water.

```json
{"fluint_script":1,"about":"Red on top, blue on the sides."}
{"variable":"Top","type":"color","default":"#c0392b","setting":true}
{"name":"point","box":"point"}
{"name":"way","box":"parts-of-place","from":{"place":"point.facing"}}
{"name":"top","box":"get:Top"}
{"name":"color","box":"mix","set":{"a":"#2c3e90"},"from":{"b":"top","by":"way.up"}}
{"name":"surface","box":"surface","set":{"roughness":0.4},"from":{"color":"color"}}
```

**`point` is where it is asked**, once for every point that is seen:

| Output | |
|---|---|
| `at` | the place in the level, in metres. The pattern goes on from one block to the next, but stays behind when the block moves |
| `on` | the place on the face, in metres, turned and moved like an [image](levels.md#images-on-faces) on it. For what has to move along |
| `facing` | the direction that the face looks in |
| `time` | seconds. Only a material that uses it makes a view draw again and again, and only while it is seen |

**`surface` is what it looks like there:** `color`, `roughness`, `metalness`, `glow` and `transparency` as in [How it reflects light](#how-it-reflects-light), and `bumps`, which is how far the point sticks out, in metres. Fluint works out the slopes itself. The box `image` looks into an image of the project.

A variable with `"of":"level"` is a [shared value](shared-values.md) of the level, as it is at that moment. On a surface that also goes for those in every cell, smooth between the cells: that is how ground looks wet where it has rained.

### Settings, and other parts

A variable with `"setting":true` can be set for each material. They are in the part `settings`, in a `.material` file beside the script, together with parts of modules:

```json
{
  "fluint_material": 1,
  "settings": { "Rust": 0.7 },
  "matter": { "density": 7850 }
}
```

`material-set "rusty steel" settings.Rust=0.7` makes that file when it is not there. For the same script in another variant, name it: `material-make "old steel" surface.script="materials/rusty steel.script" settings.Rust=0.9`. All variants share one shader, so another setting shows at once and compiles nothing.

`SurfaceSettings` is the contract for one object that wants other values than its material, also while a level plays. **Nothing uses it yet**; it is for scripts on objects.

### When something is wrong

The last version that worked stays on the screen, and the line at the bottom, `material-check` and `level-check` name the box. One that never worked is shown in its plain colour. A surface is refused when it

- uses a box made in C#, because a graphics card can only do the maths of the language,
- changes a variable of the whole script, or uses chance: the same point has to look the same each time (`noise` is the way to something irregular),
- has lists, or a function that calls itself,
- has more than 32 settings or 4 images.

### Where it shows

| | |
|---|---|
| Render | everything |
| other looks | the colour that it has on the whole |
| shadows | as for other materials: what can be looked through throws none |
| `level-picture`, `material-picture` | the calculated colours, without bumps and reflections |
| exports | images, see [In exports](#in-exports) |

A script that is transparent somewhere is drawn with the transparent things, also where it is solid.

### What it costs

A view with 400 blocks and 100 materials on an M-series Mac: 0.3 ms of the processor for 100 materials with scripts, 0.4 to 0.9 ms for 100 with images, 0.1 ms for plain ones. The graphics card needs 0.2 to 0.3 ms more for a full view of 1800 × 1200. Materials with the same script differ only in a few numbers.

Compiling happens beside the window, two at a time, and takes about 0.1 to 0.3 s for each script the first time; the driver remembers it afterwards. OpenGL cannot compile on another thread, so there it is one script in each frame, about 10 ms each. Without a script in the level nothing of this runs.

Fine patterns are not smoothed far away, as an image is, so they can flicker there.

## How heavy it is

The part `matter` has `density`, `friction`, `bounciness` and `rolling`, for [loose things](loose-things.md#how-heavy-how-smooth-how-bouncy) and what they fall on.

## A part from a module

A part is a component, like those of a level, with a description on each value:

```csharp
[MaterialPart("fire", "How it behaves in a fire.")]
public record struct Burnable(
    [Value("How well it burns.", Min = 0, Max = 1, Step = 0.01)] float Burns = 0,
    [Value("How long it burns.", Min = 1, Unit = "s")] int Seconds = 3);
```

That is all. Fluint finds it when it loads the module, `material-parts` lists it, and `material-set wood fire.burns=0.7` checks the limits. To read it, ask for `IMaterials`:

```csharp
if (materials.Find("wood")?.TryGet(out Burnable fire) == true) { ... }
```

A material without the part does not have it; it does not have a part full of zeros. Do not keep a `Material`: ask again, and compare `IMaterials.Version` to know whether something changed.

- **The module is not there:** the part stays in the file exactly as it is, and `material` says that nobody knows it. It cannot be changed, because nobody knows its limits, but it can be removed.
- **It comes, goes or is [replaced](module-hot-swap.md) while Fluint runs:** the parts are read again from the files. Unlike a component of a level, a part never stands in the way of a new version, because the file still has every value.
- **A value the part does not know**, such as one from a newer version, stays in the file too, and is mentioned.

`Fluint.Levels.Tests.Extension` in `tests` has this part and something that uses it.

## Describing values

`[Value]` is not only for materials. It is the one way to describe a value that somebody can set (`Fluint.Layer.Values`). It goes on a property or on the parameter of a record, and says the description and, where they make sense, `Title`, `Min`, `Max`, `Step`, `Unit`, `Longest` (of a text), `Files` (the endings a file may have) and `ChoicesFrom` (for a name that only the owner of the value knows, such as a layer). Type and default are those in the code: numbers, whole numbers, `bool`, `string`, enumerations and `MaterialColor`. With a `?` the value may be missing.

```csharp
var described = DescribedValues.Of(typeof(Burnable));
var fire = described.CreateDefault();                 // Burns 0, Seconds 3
described.Values[1];                                  // seconds: WholeNumber, at least 1, default 3, in s
described.Set(fire, "burns", json);                   // null, or "burns cannot be 7. It has to be a number from 0 to 1."
described.Parse("seconds", "12 s");                   // "12", from what a person typed
```

`DescribedValues` refers to the type, so make one when it is needed and do not keep it. `ValueInfo` is plain data and can be kept. `new Burnable()` has only zeros, because C# ignores the defaults of a record struct there; `CreateDefault` has them.

## Commands

| Command | |
|---|---|
| `materials` | lists them |
| `material wood` | all parts, what is wrong, and who uses it |
| `material-parts` | what a material can have: values, limits, defaults |
| `material-make wood surface.color=#a9774a` | makes a file; without a colour it gets the one the name has had so far |
| `material-set wood fire.burns=0.7 surface.width=2` | changes values, all or none. `fire` alone adds the part, `surface.image=` takes an optional value away |
| `material-remove-part wood fire` | |
| `material-check rust` | whether it is right, and what is wrong with its script |
| `material-picture rust` | draws it into `pictures/rust.png` |
| `material-delete wood` | refused while a level or prefab uses it, unless `--break-links` |
| `material-undo` | takes back the newest change, whoever made it |
| `materials-from-level` | see above |

Materials have an undo of their own, like the theme and the layout, because they belong to no single level. It holds the last 100 changes until Fluint is closed. Whatever an agent changes is said in the line at the bottom, with a button to take it back. Undo never overwrites what another program has written since: it refuses and says so.

`file-move` and `file-delete` also refuse files, and folders with files, that are in use. Renaming a material with all faces that use it does not exist yet.

## When a file changes or is wrong

Changes by Git or an editor show up by themselves, like those of prefabs. Reading `IMaterials.Version` on every frame costs two comparisons; only when something in the project changed are the files listed, and only those with another size or time are read.

A file from outside can hold anything, so nothing in it can break a level:

- **The whole file is damaged** (no JSON, a merge conflict, a name twice, larger than 64 KB, another version): the material looks as if it had no file, and commands refuse to change it.
- **One value is not allowed** (outside its limits, `NaN`, a path that leaves the project): that part is not used, the others are.
- **An image is missing:** it is mentioned, and the colour still works.
- **More than 1000 files:** only the first 1000 are read.

The reason is in the line at the bottom, in the answers of `level-open`, `materials` and `material`, and in `level-check` (rule `material`).

The file is written the same way every time: `surface` first, then the other parts by name, one value in each line. What you did not change keeps its text, down to `0.70`. JSON has no comments, so a file with comments is damaged.

## In exports

OBJ and glTF have the images, placed as in the 3D view, each picture once however many materials use it. `glb` has them inside, `gltf` and `obj` beside the file as `house.brick.png`. They are the files as they are in the project, not made smaller. The tint is in `baseColorFactor` and `Kd`. An image that cannot be read is left out, and the answer says so.

glTF also has roughness, metalness, bumps, glow (above 1 with `KHR_materials_emissive_strength`) and transparency. OBJ has them under the names that Blender reads: `Pr`, `Pm`, `norm`, `Ke` and `d`. Nothing is read back. glTF has the sun and the lamps too, with `KHR_lights_punctual`; the default sun is not in it, because it is not in the level.

Other programs cannot run a [script](#a-script-as-a-material), so it becomes images of 4 × 4 m with 1024 × 1024 pixels: colour, roughness and metalness, and bumps. They repeat without a seam. When a script looks different on floors, walls and ceilings, there are three materials: `moss`, `moss up` and `moss down`. What moves is shown at its first moment, and glow and transparency are the same everywhere, as they are on the whole. OBJ gets one number for roughness and one for metalness. The answer of the export says what was left out.

In glTF each material with a file also has its parts as `extras`: `fluint_surface`, and the others under their own names. Unity, Godot and Blender hand those to scripts.

## Who does what

| | |
|---|---|
| `IMaterials` | reads, follows, changes, takes back (`Fluint.Levels.Editor`) |
| `IMaterialPalette` | decides on the colour (`Fluint.Levels.Queries`) |
| `IMaterialImages` | reads the images, keeps them small enough, follows the files (`Fluint.Levels.Rendering`) |
| `IMaterialScripts` | the materials that are scripts: compiles them, keeps the last version that worked, calculates points in .NET (`Fluint.Scripts.Materials`) |
| `ILevelLinks` | finds the levels and prefabs that use a file: a prefab, a material, or a folder (`Fluint.Levels.Editor`) |
| `MaterialImageLibrary` | the images that were read, held by the host in `LevelWorkspace.MaterialImages`, so they stay when the module is replaced |
| `MaterialLibrary` | what was read and the history, held by the host in `LevelWorkspace.Materials`. A `Registry` of its own has one entity for each material. It is `IsDerived`: when a module goes, its components are dropped and read again |
