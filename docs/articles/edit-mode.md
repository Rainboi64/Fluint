# Edit mode

Edit mode works on the corners, edges and faces of **one block**. Select a block and press **Tab**, or use Edit in the tool bar
or the menu. The rest of the level fades and cannot be clicked. The views get a coloured frame and say which block is open.
Tab again leaves, and so does Esc when nothing is under way. The panels stay where they are.

With nothing, with several objects, with a group, an entity or a hidden block selected, the status bar says why it does not
open, and nothing else happens.

| Key | |
|---|---|
| Tab | in and out |
| 1, 2, 3 | corners, edges, faces. What is picked is kept in the other form: a face becomes its four edges |
| Click, Shift+click | pick, add or remove |
| Drag in empty space | a box: to the right picks what is completely inside, to the left everything whose lines it touches |
| Cmd/Ctrl+A | pick all |
| G, then X, Y, Z or a number | move, exactly as with objects |
| Drag something | move it: along the view, in 3D along the ground, or with an arrow along its axis |
| Arrow keys | move by one grid step |

A corner or a line can be dragged at once. The area of a face has to be picked first, because a drag that begins on it is
otherwise a box. R and S do nothing yet, and say so. Deleting, duplicating, grouping and hiding are for whole objects and
refused.

Each move is one undo step. A bent face stays one face; only `triangulate_faces` cuts it.

## What a click means

**In 3D** only what can be seen is picked. Only the block itself hides anything: what is in front of it is faded, and one works
through it.

**In a flat view** depth cannot be seen, so things lie on top of each other:

- Corners or edges that are *exactly* on top of each other are picked **together**. Dragging a corner of a wall in the top view
  moves its upper and lower end, and the wall stays upright.
- **Click again at the same place** for only the closest of them, then the next one, then all again.
- An edge seen along its length is a small square. It wins over the edges that end there.
- Of faces, one seen from its side wins, because its line is what one aims at. Then comes the one that looks at the viewer, and
  with another click the one behind it.
- A box picks at every depth.

## What is refused

`move_elements` refuses a move, and changes nothing, when the block would become flat or lose a face (`collapsed`), when a face
would cross itself (`crosses_itself`), or when the block would be turned inside out (`inside_out`). What was wrong before does not
count, so a broken block can still be repaired. While dragging, the block waits at the last place that was fine.

## Where it is kept

Edit mode is part of the selection, `LevelSession.Selection`:

```csharp
session.Selection.Editing   // Corners, Edges or Faces; null outside of Edit mode
session.Selection.Picked    // the SolidElements
```

So whoever selects something else has left Edit mode, each level is as it was left, and a replaced module goes on where the old
one was. `SolidElements` has what is needed to enter, to pick, and to go from one kind to another. When the block is
deleted, by whomever, Edit mode ends with a message. What the block no longer has is no longer picked.

## Agents

`map` shows what is open and picked. `map-edit` does what the person can do, on the person's own screen:

```
map-edit crate --elements faces --pick up
map-edit --by 0 0.5 0
map-edit --elements edges --pick 0-1 4-5 --add
map-edit --leave
```

`level-describe crate --geometry` gives the ids. The status bar says who did what, with a button to take it back, and a move is in the
undo history of the person. While the person is dragging, the command answers `busy`. To change a level without showing it,
use `level-edit` with `move_elements`.

## Adding a tool

A tool for Edit mode is an `IMapTool` with `IsForElements`. It is in the tool bar only there, and can be
[swapped in](module-hot-swap.md) while Fluint runs. The editor draws the block and what is picked. This one moves a face
outwards by one grid step with a click:

```csharp
public sealed class PushTool : IMapTool
{
    public string Id => "push";
    public string Title => "Push";
    public Key Shortcut => Key.P;
    public int Order => 10;
    public bool IsForElements => true;

    public string Hint(IMapContext context) => "Click a face to push it out by one grid step";

    public void Update(IMapContext context, InputFrame input)
    {
        if (!context.HasPointer || context.PickElements(input.Pointer, ElementKind.Faces) is not [var hit, ..])
        {
            return;
        }

        context.HoveredElements = hit.Elements;
        var selection = context.Session.Selection;
        if (input.IsMouseButtonJustPressed(MouseButton.Left) && context.Document.TryGetEdited(selection, out var block, out var solid))
        {
            var face = hit.Elements[0].A;
            var outwards = context.Document.PoseOf(block).DirectionToWorld(solid.Normal(solid.Face(face))).ToVector3();
            context.Execute(new MoveElementsRequest
            {
                Object = selection.Objects[0].ToString(), Faces = FaceSelector.Of(face), By = outwards * context.Session.Grid.Size
            });
            input.ConsumeMouse();
        }
    }

    public void Draw(IMapContext context, IMapPainter painter) { }

    public void Cancel(IMapContext context) { }
}
```

`IMapContext.BeginDrag` lets what is picked follow the mouse until the button is released, with axes, numbers, snapping, Esc and one
undo step.

R and S need no tool. They work as soon as a module has an operation named `rotate_elements` (`object`, `vertices`, `edges` or
`faces`, `axis`, `degrees`, `pivot`) or `scale_elements` (`factor` instead of `axis` and `degrees`).
