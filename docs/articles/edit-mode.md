# Edit mode

Edit mode works on the corners, edges and faces of **one block**. Select a block and press **Tab**, or use Edit > Edit mode in the menu
or the menu. The rest of the level fades and cannot be clicked. The views get a coloured frame and say which block is open.
Tab again leaves, and so does Esc when nothing is under way. The panels stay where they are.

With nothing, with several objects, with a group, an entity or a hidden block selected, the line at the bottom says why it does not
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
| M | [repeat a hole](repeat.md#holes): pick one of its walls first |
| O, or Cmd/Ctrl+B | round the picked edges, or all around the picked faces |
| Drag something | move it: along the view, in 3D along the ground, or with an arrow along its axis |
| Arrow keys | move by one grid step |

A corner or a line can be dragged at once. The area of a face has to be picked first, because a drag that begins on it is
otherwise a box. **Delete** removes picked faces; the block is open there then. Corners and edges cannot be deleted.
Duplicating, grouping and hiding are for whole objects and refused.

**Q** has these edits [around the mouse](wheel.md), each with its letter.

G, R, S, E, I and O are also in the menu Edit. Each time is one undo step. A bent face stays one face; only `triangulate_faces` cuts it.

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
A copy of a prefab has no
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
- E and I need faces. A block is closed, so a corner or an edge alone cannot come out of it, and the line at the bottom says so.
- Pushing in a whole side, or pulling out a face beside a wall, is refused: the new sides would lie on the old ones. G moves
  the face instead. For a pit, press I first and then E with the inner face.

## Round edges

**O** makes edges round: the picked ones, all around the picked faces, or, outside of Edit mode, all edges of the selected block. Of a cylinder those are its
two rims. Then the size follows the mouse. The further it goes, whichever way, the rounder. Scroll and digits set it too. A click or Enter ends it, Esc takes
it back.

- **The size is the radius**: the edge looks as if a ball of that size had rolled along it. At square edges that is also how far the faces beside it
  become shorter.
- **Steps** say how many flat parts an edge becomes. 1 is a bevel. More are round, and are shaded smoothly. While the size follows the mouse, **N**
  makes scrolling and digits set them, and N again goes back to the size. Details has the number too.
- **Outer edges lose something, inner ones are filled up.** At a corner where several meet, the surface goes on. At a cube that is a part of a ball.
- **What does not fit stops** at the largest size that does, and the text beside the mouse says so. There a face can be used up completely: a cube
  whose edges are half as round as it is wide is a ball.
- **An edge that ends in the middle of a row**, as when only one edge around the end of a cylinder is picked, gets a small upright wall there.
- The faces keep their numbers, materials and images. A new face has the material of the larger face beside it.
- A round face stays an ordinary face. It can be picked, cut, pulled out and exported.

Refused are edges where the block is open (`open_edge`), edges that do not bend (`flat_edge`), blades (`too_sharp`), and more steps than fit
into something tiny (`too_many_steps`).

What is round is marked on the face: `SolidFace.Smooth`. Two faces that share a mark are one surface. `SolidShading` says from it where the surface looks at each
corner. The views, the pictures and the exports all ask it, so they agree. It also finds the sides of cylinders and the like, which have no marks. The lines inside
of a round surface are only drawn where they are its outline, and some looks show with a thin line where it ends, see [What is round](view-looks.md#what-is-round).
In Edit mode all edges are there.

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
map-edit --round 0.1 --steps 6
map-edit --extrude -1
map-edit --scale 0.5 1 0.5
map-edit --rotate 45 --axis y
map-edit --elements edges --pick 0-1 4-5 --add
map-edit --leave
```

`level-describe crate --geometry` gives the ids. The line at the bottom says who did what, with a button to take it back, and each change is one step in the
undo history of the person. While the person is dragging, the command answers `busy`. To change a level without showing it,
use `level-edit` with `move_elements`, `rotate_elements`, `scale_elements`, `extrude_faces`, `inset_faces` or `round_edges`.

## Drawing blocks

The block tool (**B**) builds with the mouse. It is not a part of Edit mode, but what it draws can be edited there.

| You | |
|---|---|
| drag | a box, or the shape chosen in Details |
| click, click, click | the corners of any other shape. A click on the first one, or Enter, closes it |
| scroll while a line is drawn | bends the line, at most to a half circle. Shift: finer |
| type digits | the line is exactly this long. Enter or a click sets the point |
| Backspace, or Cmd/Ctrl+Z | one point back |
| Esc or a right click | gives it up |
| double click a face, in 3D | pulls that face out, or pushes it in |

Points go to the grid, and to earlier points and corners of the face they are nearly in line with; a thin line then shows to which.
Cmd/Ctrl switches both off. A shape that crosses itself or has no area stays open, and the line at the bottom says why.

**On a block**, in every view, the shape lies on the surface under the mouse: the top, a wall, a slope. In a flat view that is the nearest
surface facing you, and what counts is what the shape begins over. Then it is pulled, without a button:

- **up**, out of the surface, it becomes a new block;
- **down**, into the block, it cuts a hole of that shape, and at the far side it goes right through.

Move the mouse, scroll one grid step at a time, or type a number, with a minus for down (`-0.5`). The number beside the mouse says which
way it goes: `0.5 m`, `0.5 m deep`, `right through`. A click or Enter finishes, Esc leaves nothing; it is one undo step.

A flat view cannot show the depth, so there the mouse does not change it, only scrolling and digits do. It begins with an inset of one grid
step, in a thin block with half of its thickness, and after that like the last time. A shape that reaches over the edge of the block cuts what
there is of it.

**Doors and windows** are drawn on a wall, in every view: `Q R D` or `Q R W`, and drag from one corner to the other. The hole, the frame and the leaf or the pane are there at once, as deep as the wall is thick. A door goes down to the
foot of the wall when it is drawn nearly that far. Details has their settings. Any other shape for which an operation asks for a `wall`, a point `at` it, a `width` and a `height` is drawn the same way.

**A roof** (`Q R O`) is drawn from corner to corner over the walls. How far it is pulled up is how high its ridge is.

Some things cannot be cut: copies of prefabs, and nothing can be cut in a shape such as stairs. Then the line at the bottom says why,
and nothing is built instead.

**On the ground in 3D** the shape is pulled up, or below the ground: `0.5 m down`.

**Beside everything in a flat view** the block is there at once, as deep as the last one. As long as it is the thing just made, scrolling in
that view or typing a number changes its depth, and past zero, or with a minus, it goes on at the other side of the plane: `0.5 m down` in the top view,
`0.5 m to the back` in the others. Enter ends that, and scrolling zooms again.

What was just drawn can be changed with its handles. A drag or a click inside it draws on it; **G** moves it.

### How many corners, how many parts

**N** gives scrolling and digits another job: while the rectangle is drawn, while it is pulled, and as long as the block can still be
adjusted. The mouse goes on doing what it did. The number is beside the shape, and the line at the bottom says what N does next.

1. **N: how many corners** the shape in the rectangle has, up to 128. It always fills the rectangle, on slopes too. 3 is a triangle, 6 a hexagon,
   4 the box. 1 is round, an ellipse when the rectangle is not a square, and 2 is a lens. A hole gets the same shape. A shape that has a number of its own
   uses that instead: the sides of a cylinder, the steps of stairs.
2. **N again: into how many parts** its surface is divided, up to 32. **X**, **Y** and **Z** choose one direction, and the same key again all of them. Every point
   that is shown is a corner that Edit mode can move. On a slope the directions are those of the slope. A hole is not divided.
3. **N once more**: scrolling and digits are for the height or the size again.

What has no number of corners to choose, such as an outline drawn with lines, begins with the parts. The next block is a plain box in one piece again; only the
numbers of a cylinder and the like stay, because they are the options in Details. Details has all these numbers too. For agents they are
`corners` of `create_prism` and `subtract`, and the operation `divide`.

Lines that are not closed yet are only in the tool: nobody else sees them, and there is nothing to undo. Other tools and agents get
the same results from the operations `create_prism` and `subtract`, see [outlines](levels.md#outlines).

## Spin and pipes

Two more tools make a block from lines. Both are in the menu Tools and in the [commander](commander.md).

**Spin (K)** turns an outline around an axis: a vase, a wheel, a dome, a bend.

1. Click the corners of the outline and close it, as with the block tool. Scrolling bends the last line.
2. Click the axis: one of the lines of the outline, or two points beside it. The result is shown before you click.
3. It is there, all the way around. Scrolling changes the angle by 15 degrees, with Shift by 1; digits give it exactly, with - for the other way. **N** makes
   scrolling and digits set how many steps it has, and N again goes back.

**Pipe (U)** needs only the line.

1. Click its points. **X**, **Y** or **Z** sends the next piece along that axis, also straight up; after it one goes on at that height. Scrolling bends the last piece, digits give its length.
2. A double click or Enter ends the line. A click on the first point closes it.
3. Scrolling or digits change the radius, with Shift finer, and **N** the number of sides: 4 is a square duct. The next pipe begins with the same numbers.

For a rail or a cornice, choose *outline* in the details of the tool. You draw the outline first, and then the line it goes along; scrolling changes its size.

**A face instead of an outline**: double click it with one of the two tools, or pick it in Edit mode and press K or U. The line then begins in the middle of the face.
The block it belongs to stays as it is, and the new one is a block of its own.

Until the last click it can still be changed, also in the details. The click or Enter keeps it, Esc takes it back, and all of it is one undo step. When a pipe is too thick for a
bend, the number turns red and the line at the bottom says what would fit.

Agents have the operations `spin` and `follow`, see [outlines](levels.md#turned-around-an-axis-or-pulled-along-a-line).

## Scrolling while something is made

Scrolling moves the view, except while something is being made that it can change. Then it goes in steps, and the mouse counts on from there:

| What | One step | With Shift |
|---|---|---|
| Pulling up a shape, a face, a rim | a grid step | a quarter of it |
| Bending a line | half a grid step | an eighth |
| G, or dragging | a grid step the way it is going | a quarter; in a drag with the mouse Shift already means "one direction" |
| R, or turning with the ring or the knob | 15°, up is counter-clockwise | 1° |
| S | 0.1 | 0.01 |
| **N** while a block is made | one corner, or one part | the same |
| The angle of a spin | 15° | 1° |
| The radius of a pipe | half of its first digit: 10 cm, 15, 20 | a tenth |
| A stroke of the [brush](brush.md) | a grid step wider, or further apart | Shift already means "straight" |

Up, away from you, is always more, also with "natural" scrolling on macOS. Windows and Linux do not tell which way
scrolling is set, so there it follows the setting. One notch of a wheel is one step. On a touchpad 22 points are one, and what glides on after the
fingers are lifted does not count. The view can still be moved: right or middle drag, pinch, and Cmd/Ctrl with scrolling.

## Adding a tool

A tool that makes something scrolling can change says so with `TakesScroll`, only while it is making it, and reads whole steps from
`IMapContext.Scroll`. `GiveUp` is asked when the right button was clicked. For one number that follows the mouse there is `BeginAmount`, which
does all of that by itself. Give it a `Start` when it should show something in a view that looks along the direction, and a `Hint` that says what more and less mean.
`Counts` is for whole numbers that can be changed meanwhile, as the block tool does with N: while an `IMapCounts` is on, it gets scrolling and digits.

A tool for Edit mode is an `IMapTool` with `IsForElements`. It is in the menu Tools only there, and can be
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
