# Prefabs

A prefab is a file of the project, such as `prefabs/door.prefab`, that levels hold **linked copies** of. Change the prefab and every copy changes. Each copy keeps its own position, rotation and size.

## Try it

In a level `house` with a group `tree`, made of a `trunk` and a `crown`:

```
level-open house
level-edit {"op": "make_prefab", "objects": ["tree"], "prefab": "tree"}
level-edit {"op": "place_copy", "prefab": "tree", "position": [4,0,2], "rotation": [0,30,0], "size": [1.2,1.2,1.2]}
level-save
level-open tree.prefab
level-edit {"op": "scale", "objects": ["crown"], "factor": [1,1.5,1]}
level-save
level-open house
```

Both trees are higher now. The level was not changed by that: it has no new undo step and nothing to save.

## In the map editor

| | |
|---|---|
| Make one from objects | select them, then Object > Make prefab, or right-click them. They become the first copy, in one undo step |
| Start from nothing | File > New prefab. Save asks for a name and puts it into `prefabs/` |
| Make one of a whole level | File > Save as prefab. The level stays open and is not changed or saved. Its zero point is where copies are placed |
| Place a copy | drag the prefab from the [Files panel](project-files.md#the-files-panel) into a view. It follows the mouse on the grid, freely with Cmd or Ctrl, and stands on what is under it in the 3D view |
| Change a prefab | double click it in Files, or double click a copy in a view or in Objects, or Open prefab in the menus and in Details. File > Open lists prefabs too |
| Go back to the level | a click on "house" in the line at the top, or File > Back to house |
| Make a copy independent | Detach copy, in the same places |

A prefab opens beside the level, so nothing has to be saved first and both keep their undo steps. While one is edited, the title and the line at the top say so, and a ring in the views marks the zero point, where a copy is placed. In Objects, copies have an icon with a filled top; a red dot means a placeholder, and Details says why.

A click with the right button opens the menu in every view and in Objects; a drag with it moves the camera as before. The actions `map.make_prefab`, `map.open_prefab`, `map.detach_copy`, `map.file.new_prefab`, `map.file.save_as_prefab` and `map.file.back` have no keys until you give them some in the settings for key bindings.

With commands, the same is `level-new --prefab`, `level-save house.prefab --copy`, `level-open door.prefab`, and the operations below.

## A whole building

![The Sponza courtyard](images/sponza/courtyard.jpg)

`samples/start/sponza` is a project with one level, a courtyard with two floors of arches. The [start screen](start-screen.md) opens a copy of it. It is made of 16 prefabs:
a column, an arch, a vault, a curtain and so on. Only one long side and one short side were built, and [repeats](repeat.md) mirror them. So a change of `column.prefab` changes every column:

![The column before and after a change, and the gallery with it](images/sponza/column.jpg)

Everything in it can be edited. The stone of the columns is calculated by a [script](scripts.md), and the light comes from the sun and four lanterns.

It is our own model after the courtyard of the Sponza Palace in Dubrovnik, and not the well-known one of Crytek or Intel. The images are from [Poly Haven](https://polyhaven.com), under CC0.
`CREDITS.md` in its folder names each of them.

## The files

A copy is one line in the level, whatever the prefab contains:

```
{"id":"168653e46975a833-5","fluint.name":{"value":"tree-1"},"fluint.prefab":{"path":"prefabs/tree.prefab","size":[1.2,1.2,1.2]},"fluint.transform":{"position":[-0.5,-0.1,10.5],"rotation":[0,-0.087155744,0,0.9961947]}}
```

`size` is left out when it is 1. A prefab file looks like a [level file](levels.md#level-files), with another first line:

```
{"fluint_prefab":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}
{"id":"168653e46975a833-1","fluint.name":{"value":"trunk"},"fluint.solid":{…}}
```

## Operations

Each is one undo step.

| Operation | |
|---|---|
| `make_prefab` | saves objects as a new prefab and puts a copy in their place. The origin is the middle of their underside, unless `origin` says otherwise |
| `place_copy` | places a copy, with `position`, `rotation`, `size`, `name` and `group` |
| `detach_copy` | turns copies into normal objects, in a group with the name and id of the copy. Copies inside of them stay linked |

- Everything that works on whole objects also works on copies: move, rotate, scale, duplicate, delete, rename, group.
- What is inside a copy cannot be changed there. Such an edit is refused with `inside_copy` and the hint to open the prefab or to detach the copy.
- A copy that is turned within the selection cannot be scaled unevenly along the axes of the level, because it would become crooked (`cannot_skew`). Use the same factor for all axes, turn it back first, or detach it.
- Undoing `make_prefab` brings the objects back and leaves the file, because another level may use it by then. Doing the same again accepts the identical file. A different prefab with that name is never replaced.
- Textures that are fixed to the world are fixed to the prefab in a copy, so they move along with it.
- When a level and a prefab both choose a colour for the same material, that of the level counts. Both come before the colour in the [file of the material](materials.md).

## Changing a prefab

A prefab opens as a document of its own, with its own undo steps. Copies change when it is **saved**, in all open levels. Another program can also change the file, for example a Git checkout; the copies follow without anybody asking.

## Prefabs in prefabs

They work. A prefab that would contain itself is refused with `prefab_cycle` and the whole way round, such as `a.prefab → b.prefab → a.prefab`. When files from outside do it, their copies show a placeholder.

So that no file can freeze Fluint, there are limits, counted before anything is built:

| | |
|---|---|
| Prefabs inside each other | 8 |
| Objects in a prefab, with what is in prefabs inside it | 20,000 |
| Objects in copies, in a level | 1,000,000 |
| Different prefabs in a level | 1000 |
| Size of a prefab file | 20 MB |
| `size` of a copy | 0.001 to 1000 |

An object counts once, and once more for every 100 corners.

## When a prefab is missing or damaged

The level opens, and nothing in it is lost. The copy is drawn as a magenta cube of one metre, keeps its link, and can be selected, moved, deleted and saved. `level-open` and the map editor say why, and `level-check` reports it with the rule `prefab`. Once the file is right again, so is the copy.

**Moving, renaming or deleting a prefab breaks its links**, because a link is the path. So `file-move` and `file-delete` look through all levels and prefabs of the project, also closed ones, and refuse with a list when there are copies. `--break-links` does it anyway (`break_links` for an agent). If another program renames the file, the copies show placeholders until a prefab is at the old path again.

Links are not rewritten. That would change many files at once, among them levels that are open with unsaved changes or that are damaged, and a failure halfway would leave a project that is hard to repair.

## Export

Every format gets the real content, never placeholders; `level-export` warns about those.

- glTF: a copy is a node with its parts as children. Copies of the same size share their meshes. Another size gets meshes of its own.
- OBJ has no shared meshes, so every copy is written in full.

Faces stay whole as described in [Bent faces](levels.md#bent-faces).

## How it works

A copy is one entity with a `PrefabLink` and a pose. What is in the prefab is **looked up when somebody asks**, and never becomes entities of the level:

```csharp
foreach (var piece in document.PiecesOf(entity))
{
    // piece.Solid is shared by all copies of this size; piece.Pose is where it is in this copy.
}
```

Drawing, clicking, checking, queries, `subtract` and export all use `PiecesOf`, which gives one piece for a normal block too. The other way would have been entities that exist while the level is open and are not saved. This one was chosen because:

- Moving a copy, and undoing it, changes one component. People who work together only have to exchange that one.
- A changed prefab touches no entity. So there is nothing to undo, nothing to save, and nothing that could get out of step.
- A thousand copies share the same solids, so they are cut into triangles and exported once.

`IPrefabs`, implemented in `Fluint.Levels.Editor`, reads the files. `IPrefabs.Update(document)` compares `IVirtualFileSystem.Revision` and the revision of the document, and does nothing if both are as before, so it is called on every frame. When some file of the project has changed, a prefab is opened again only if its size or time is another one, or was from the last two seconds. There is no event, for the reason given in [Project files](project-files.md). Whoever keeps something calculated from a level compares `ContentRevision`, which also goes up when a prefab changed, and not `Revision`.

Measured with 1000 copies in a debug build: moving one takes 4 ms, a changed prefab 3 ms, opening the level 21 ms, a frame without changes less than 0.001 ms.

## What it does not do yet

- A copy cannot differ from its prefab in anything but position, rotation, size, and the settings of its [scripts](scripts.md#a-prefab-with-a-script-is-an-actor).
- `level-check` does not compare the parts of one copy with each other. Open the prefab and check it there.
- A prefab with nothing in it shows nothing in the views, but is in the list of objects.
