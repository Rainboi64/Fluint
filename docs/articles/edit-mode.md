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
| G, R, S, then X, Y, Z or a number | move, turn, scale, exactly as with objects |
| E | extrude: the picked faces come out along their normal, with new sides |
| I | inset: a smaller face inside of each picked one |
| Drag something | move it: along the view, in 3D along the ground, or with an arrow along its axis |
| Arrow keys | move by one grid step |

A corner or a line can be dragged at once. The area of a face has to be picked first, because a drag that begins on it is
otherwise a box. Deleting, duplicating, grouping and hiding are for whole objects and refused.

G, R, S, E and I are also in the tool bar and in the menu Edit. Each time is one undo step. A bent face stays one face; only `triangulate_faces` cuts it.

## Inside of a group

For whole objects in a group there is no mode to switch on:

| | |
|---|---|
| Click | selects the outermost group |
| Double click | goes inside of it and selects what is under the mouse, which can be a group again. Each double click is one step |
| Click or drag a box, inside | selects what is directly in the group. The rest of the level is faded, and one works through it |
| Esc, or a click on empty ground | one step out. What is selected stays selected; the next time, at the top, nothing is |
| Click on something outside | selects it, and one is where that is |
| Alt+click | selects one object without going inside |

The path at the top of every view, such as `Level > house > furniture`, says where one is. A click on a step goes back to it.
Something that [has grown](living-things.md#in-the-map-editor) works the same way with its pieces. A copy of a prefab has no
inside: a double click opens the prefab.

Copies of what is in the group are in it too. A new block, or a file dragged into the view, is not: it is selected, so one is
outside then. When the group is deleted or hidden, by whomever, one is outside of it.

This belongs to the person's own session (`LevelSession.Inside`). It is no undo step, is not saved, and others do not see it.
`map` tells an agent.

## Extrude and inset

After **E** the new faces are picked and follow the mouse until a click or Enter. Digits give the exact distance, `-` pushes in,
Cmd/Ctrl switches snapping off. Where the view looks along the direction, as in the top view with the top of a block, up on the
screen is out. **I** works the same way: the further the mouse goes, whichever way, the wider the rim.

- **Esc or a right click takes back all of it.** So does a click before the mouse has moved: unlike in Blender, there are never
  new faces of no depth on top of the old ones.
- **Picked faces that touch come out as one piece**, with nothing between them, along their average normal. A large face counts
  more than a small one. Faces that do not touch each go their own way, by the same distance.
- **New faces have the material and texture settings of the face they grew from.** That face keeps its id. A bent face stays one
  face.
- **I insets each picked face on its own**, also when they touch.
- E and I need faces. A block is closed, so a corner or an edge alone cannot come out of it, and the status bar says so.
- Pushing in a whole side, or pulling out a face beside a wall, is refused: the new sides would lie on the old ones. G moves
  the face instead. For a pit, press I first and then E with the inner face.

## Materials and images

With faces picked, Details shows their material and how its image lies on them: how far it is shifted right and up, width and height of one repeat, angle, and the
buttons Fit and Reset. What is typed is for all picked faces and is one undo step, also when a number is dragged. See
[Images on faces](levels.md#images-on-faces).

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

An operation on corners, edges or faces is refused, and changes nothing, when the block would become flat or lose a face
(`collapsed`), when a face would cross itself or the block would touch or go through itself (`crosses_itself`), or when the block
would be turned inside out (`inside_out`). So a pit cannot come out at the bottom. What was wrong before does not count, so a
broken block can still be repaired. While something follows the mouse, a place that is refused shows the block as it was at the
start, and the next place may be fine.

All of them share these checks, in `SolidChecks`. `extrude_faces` also refuses `folds_over` (the new sides would lie on old faces)
and `no_direction` (touching faces that look to opposite sides), and `inset_faces` a rim that does not fit (`too_wide`).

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
map-edit --inset 0.25
map-edit --extrude -1
map-edit --scale 0.5 1 0.5
map-edit --rotate 45 --axis y
map-edit --elements edges --pick 0-1 4-5 --add
map-edit --leave
```

`level-describe crate --geometry` gives the ids. The status bar says who did what, with a button to take it back, and each change is one step in the
undo history of the person. While the person is dragging, the command answers `busy`. To change a level without showing it,
use `level-edit` with `move_elements`, `rotate_elements`, `scale_elements`, `extrude_faces` or `inset_faces`.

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

`IMapContext.BeginAmount` does the same for any operation with one number, with no button held, as E and I do. The operation is
run again from the beginning for every new number, whichever module it is from:

```csharp
context.BeginAmount(new MapAmount
{
    Label = "extrude faces",   // the undo step
    Along = outwards,          // where the mouse makes the number larger; leave it out for "how far the mouse has gone"
    Origin = middleOfTheFace,  // ends on the grid
    Request = distance => new ExtrudeFacesRequest { Object = block, Faces = faces, Distance = distance }
}, input.Pointer);
```

The keys, buttons and menu items for G, R, S, E and I are one list, `FollowActions`. A new operation that puts corners somewhere
else derives from `ElementOperation` and only says where each one goes.
