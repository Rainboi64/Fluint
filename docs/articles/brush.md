# The brush

The brush paints with any [script](scripts.md) that grows something. What it leaves is an ordinary [living thing](living-things.md), so its seed, its settings and its single pieces can be changed later.

Press `P`, and choose the script in Details. Copy scripts from `samples/scripts` into the folder `scripts` of the project to try it.

| You | The script gets | A sample |
|---|---|---|
| click, or drag for many | a point | `leafy-tree`, `ivy`, `snowflake` |
| drag a line | a line | `fence` |
| drag around an area | an area | `stones` |
| drag around an area, then pull it up | an area with a height | |

It works in every view. A flat view paints on what you see in it from the front.

- **Shift** makes a line straight and an area a rectangle.
- Clicks and straight strokes go to the grid. Cmd/Ctrl switches that off. Lines drawn by hand never do.
- **Scrolling** in the middle of a stroke with many things changes how wide it is, or how far apart they are when it has no width. It is the setting in Details, so it stays for the next stroke.
- **Escape** gives the stroke up. Pressed again, it leaves the brush.
- While you draw, the stroke and everything it will make are shown. Nothing is in the level before you let go, and then it is one undo step.

## The script decides

The events in a script say what it can grow from: `grow-from-point`, `grow-from-line`, `grow-from-area` and `grow-from-volume`. It can have several, as `fence` has two. The brush offers only what fits.

A script that grows from a **point** is planted many times along the stroke. Each is a thing of its own with its own seed. Only here do these settings count:

| | |
|---|---|
| Spacing | how far apart they are |
| Width | how wide the stroke is. 0 puts everything exactly on it |
| Chance | 0 for straight rows, 1 for anywhere |

Every other script gets the whole stroke as **one** thing.

**Upright** lets everything stand straight up. Without it, things lean the way the surface does. On a wall, the north of a thing then points up the wall.

Going back over the same stroke fills gaps and plants nothing twice. Past an edge, nothing is planted. One stroke makes at most 2000 things.

## A script as a brush

A script with the event `held` can be held as a brush too. It does not have to grow anything. It is in the same list. The event comes again and again while the mouse is down, with the place, `size` (half of the width) and `strength`, and the script does what it wants with that. `samples/scripts/plant.script` plants copies of a prefab.

- In a level that does not play, a stroke builds into the level and is one undo step. Escape takes it back.
- In a level that plays, the script is one more in it. It stays until the level stops, and Stop takes away what it made.

Its settings are those in the file.

A script can also leave the building to others and only raise a [shared value](shared-values.md) where it is held, as `clouds.script` in `samples/world` does. To shape the ground by hand there is the tool [Sculpt](shared-values.md#by-hand).

## What it paints on

Whatever is under the stroke: a block, a copy, something living. There is nothing to choose. The new thing then [grows on it](living-things.md#growing-on-other-things): it follows when that is moved, and grows again when that gets another form. Of many things, each grows on the one it stands on. One long thing grows on all that its stroke has touched. Painted on nothing, it stands on the ground.

The brush looks through what the same script has grown. Otherwise the second stroke would climb onto the first. The operation can do it, with `on`.

## For agents

```
level-edit {"op": "paint", "script": "leafy-tree", "points": [[0,0,0],[20,0,4]], "spacing": 3, "width": 6, "chance": 0.8}
level-edit {"op": "paint", "script": "stones", "points": [[0,0,0],[8,0,0],[8,0,8],[0,0,8]], "on": ["hill"]}
```

`paint` does exactly what the brush does, which runs it itself. With `on`, every point goes to the nearest place on those things, so a rough height is good enough. `kind` chooses between the things a script can grow from, and `height` is for `volume`.

## Parts

| In `Fluint.Layer` | |
|---|---|
| `Brush`, `Stroke` | the settings, and one stroke |
| `IStrokes` | works out what a stroke makes. The preview and `paint` both ask it. Implemented in `Fluint.Growing` |
| `IToolSettings` | lets any tool of the map editor show settings in Details |
| `IMapContext.PickSurface` | the surface under the mouse, in every view |
