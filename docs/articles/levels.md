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
level-save two-rooms.fluint
level-export glb
```

`--project <folder>` chooses another project folder. Commands cannot read or write level files outside of it. `level-operations` lists what `level-edit` accepts, `level-operations create_room` explains one.

![Plan of the sample level](../../samples/levels/pictures/plan.png)

## Conventions

1 unit is 1 metre. Right-handed: x points east, y up, z south, so "forwards" is -z (north). Angles are in degrees, counter-clockwise when the axis points at you. glTF uses the same axes, so nothing is turned on export.

## The parts

| Contract (`Fluint.Layer`) | Lifetime | Implemented in | Who replaces or extends it |
|---|---|---|---|
| `ILevelEditor` | singleton | `Fluint.Levels.Editor` | replace, to change how edits, transactions and undo work |
| `ILevelDocuments`, `ILevelPaths` | singleton | `Fluint.Levels.Editor` | replace |
| `ILevelOperation` | instanced | `Fluint.Levels.Operations` | **add your own**: a new operation appears in `level-edit` by itself |
| `ISolidSplitter` | singleton | `Fluint.Levels.Operations` | replace, for a better cutting algorithm |
| `ISolidTriangulator` | singleton | `Fluint.Levels.Queries` | replace |
| `ILevelQueries` | singleton | `Fluint.Levels.Queries` | replace |
| `ILevelExport` | singleton | `Fluint.Levels.Export` | replace |
| `ILevelExporter` | instanced | `Fluint.Levels.Export` | **add your own**: a new format appears in `level-export` |
| `ILevelViewRenderer` | singleton | `Fluint.Levels.Rendering` | replace |
| `ICommand` | instanced | `Fluint.Levels.Commands` | add your own |
| `ILevelFileStore` | host instance | `Fluint.Storage` | the program that hosts the modules |

No module refers to another one, and none keeps state: documents, sessions and undo histories are plain data that the host holds. That is why all modules can be replaced while a level is open.

The documentation of `ILevelOperation` has a complete operation to copy. `tests/Fluint.Levels.Tests.Extension` is a module that adds one operation and one exporter.

## What belongs into Fluint.Layer

The question is: *would two implementations that differ here corrupt documents or confuse callers?*

- **Stays**: `Solid`, `SolidTopology` (what "neighbour" and "closed" mean), `TextureMapping.Project` (what the stored numbers mean), `LevelJson` (the file and request format), and the parts of `PolygonMath` with one right answer, such as an area or a normal.
- **In modules**: triangulation, cutting, validation, comparing, path rules, every operation. There are several good ways to do these.

## Project files

A `.fluint` file is an SQLite database with the application id `FLPR`: a row per object, and a row of JSON per component. Saving is one transaction. Components that this version does not know are kept as they are.
