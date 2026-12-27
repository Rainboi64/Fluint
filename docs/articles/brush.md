# The brush

The brush plants copies of a [prefab](prefabs.md): trees, stones, posts, lamps. What it leaves are ordinary linked copies, so each of them can be moved, turned and scaled later, and when the prefab changes, so do all of them.

Press `P`, and choose the prefab in Details or on the [wheel](wheel.md). A click plants one, and dragging a line of them. It works in every view. A flat view paints on what you see in it from the front.

- **Shift** makes a stroke straight.
- Clicks and straight strokes go to the grid. Cmd/Ctrl switches that off. Lines drawn by hand never do.
- **Scrolling** in the middle of a stroke changes how wide it is, or how far apart the copies are when it has no width. It is the setting in Details, so it stays for the next stroke.
- **Escape** gives the stroke up. Pressed again, it leaves the brush.
- While you draw, the stroke and every copy it will make are shown. Nothing is in the level before you let go, and then it is one undo step.

| Setting | |
|---|---|
| Prefab | what it paints |
| Spacing | how far apart the copies are |
| Width | how wide the stroke is. 0 puts everything exactly on it |
| Chance | 0 for straight rows, 1 for anywhere |
| Upright | everything stands straight up. Without it, copies lean the way the surface does. On a wall, the north of a copy then points up the wall |

Going back over the same stroke fills gaps and plants nothing twice. Past an edge, nothing is planted. One stroke makes at most 2000 copies.

## What it paints on

Whatever is under the stroke: a block, a copy, [ground](ground.md). Painted on nothing, a copy stands at the height of the grid. The brush looks through copies of the same prefab. Otherwise the second stroke would climb onto the first.

## For agents

```
level-edit {"op": "paint", "prefab": "tree", "points": [[0,0,0],[20,0,4]], "spacing": 3, "width": 6, "chance": 0.8}
level-edit {"op": "paint", "prefab": "stone", "points": [[0,0,0],[8,0,0],[8,0,8]], "on": ["hill"]}
```

`paint` does exactly what the brush does, which runs it itself. With `on`, every point goes to the nearest place on those things, so a rough height is good enough.

## Parts

| In `Fluint.Layer` | |
|---|---|
| `Brush`, `Stroke` | the settings, and one stroke |
| `IStrokes` | works out where the copies of a stroke stand. The preview and `paint` both ask it. Implemented in `Fluint.Levels.Queries` |
| `IToolSettings` | lets any tool of the map editor show settings in Details |
| `IMapContext.PickSurface` | the surface under the mouse, in every view |
