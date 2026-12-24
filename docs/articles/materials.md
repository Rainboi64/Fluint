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
- `surface` is what Fluint itself knows: a picture, a colour, and how many metres of a wall the picture covers. The picture is only stored and checked so far; views show the colour.
- Every other group is a **part** that a module has added.

## From a name to a file

A face holds a name, as it always did. The name leads to exactly one file:

| Name on the face | File |
|---|---|
| `wood` | `materials/wood.material` |
| `roof/tiles` | `materials/roof/tiles.material` |

A `.material` file outside of `materials/` is not used. A name without a file is fine: most levels have no such files and stay valid without being changed. The same goes for a name that cannot be the name of a file, such as `what?`.

A face is shown in the first of these that there is:

1. the colour set inside the level (`set_material_color`),
2. the colour that a [prefab](prefabs.md) in the level brings along,
3. the colour in the file,
4. the colour that the name suggests, see [Colours](levels.md#colours).

`materials-from-level` turns the colours that are set in a level into files. The level looks the same afterwards. A file that exists is never changed: when its colour differs, the level keeps its own and the answer says so. It is one undo step in the level, and one of materials (`material-undo`) for the files.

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

`[Value]` is not only for materials. It is the one way to describe a value that somebody can set (`Fluint.Layer.Values`). It goes on a property or on the parameter of a record, and says the description and, where they make sense, `Title`, `Min`, `Max`, `Step`, `Unit`, `Files` (the endings a file may have) and `ChoicesFrom` (for a name that only the owner of the value knows, such as a layer). Type and default are those in the code: numbers, whole numbers, `bool`, `string`, enumerations and `MaterialColor`. With a `?` the value may be missing.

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
| `material-delete wood` | refused while a level or prefab uses it, unless `--break-links` |
| `material-undo` | takes back the newest change, whoever made it |
| `materials-from-level` | see above |

Materials have an undo of their own, like the theme and the layout, because they belong to no single level. It holds the last 100 changes until Fluint is closed. Whatever an agent changes is said in the status bar, with a button to take it back. Undo never overwrites what another program has written since: it refuses and says so.

`file-move` and `file-delete` also refuse files, and folders with files, that are in use. Renaming a material with all faces that use it does not exist yet.

## When a file changes or is wrong

Changes by Git or an editor show up by themselves, like those of prefabs. Reading `IMaterials.Version` on every frame costs two comparisons; only when something in the project changed are the files listed, and only those with another size or time are read.

A file from outside can hold anything, so nothing in it can break a level:

- **The whole file is damaged** (no JSON, a merge conflict, a name twice, larger than 64 KB, another version): the material looks as if it had no file, and commands refuse to change it.
- **One value is not allowed** (outside its limits, `NaN`, a path that leaves the project): that part is not used, the others are.
- **A picture is missing:** it is mentioned, and the colour still works.
- **More than 1000 files:** only the first 1000 are read.

The reason is in the status bar, in the answers of `level-open`, `materials` and `material`, and in `level-check` (rule `material`).

The file is written the same way every time: `surface` first, then the other parts by name, one value in each line. What you did not change keeps its text, down to `0.70`. JSON has no comments, so a file with comments is damaged.

## In exports

OBJ, glTF and pictures use the colours. In glTF each material with a file also has its parts as `extras`: `fluint_surface`, and the others under their own names. Unity, Godot and Blender hand those to scripts.

## Who does what

| | |
|---|---|
| `IMaterials` | reads, follows, changes, takes back (`Fluint.Levels.Editor`) |
| `IMaterialPalette` | decides on the colour (`Fluint.Levels.Queries`) |
| `ILevelLinks` | finds the levels and prefabs that use a file: a prefab, a material, or a folder (`Fluint.Levels.Editor`) |
| `MaterialLibrary` | what was read and the history, held by the host in `LevelWorkspace.Materials`. A `Registry` of its own has one entity for each material. It is `IsDerived`: when a module goes, its components are dropped and read again |
