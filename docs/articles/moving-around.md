# Moving around in a level

In a flat [view](views.md) the wheel zooms towards the mouse and the right button drags the picture. In a 3D view there are three ways:
turn around something, hold the right button, or walk.

## Turning and zooming

| | Mouse | Touchpad |
|---|---|---|
| Turn around the selection, or the middle of the view | hold the middle button, or Alt with the right one | two fingers |
| Drag the picture | Shift with the middle button | Shift with two fingers |
| Zoom to what is under the mouse | wheel | pinch, or Cmd with two fingers |
| Look around and fly for a moment | hold the right button, with W A S D, E up and Q down | |

With something selected, the view turns around the middle of it. With several things selected it is the middle of the box around all of them.
Otherwise the view turns around its own middle. Where the mouse is does not matter. While you turn, a small mark shows the point.

- Selecting something does not move the picture. The view turns around it where it is, also when it is at the side.
- A selection that is not in the view does not count, and neither does one that you are inside of or whose middle is behind you.
- In [Edit mode](edit-mode.md) it is the block, or the corners, edges and faces that are picked.
- Every view remembers how deep its middle is. **F** sets it, and dragging the picture takes it along. After zooming, flying or walking it is
  as deep as what is in the middle then. With nothing there it stays as it was.

Zooming goes to what is under the mouse, and gets slower as you come closer. In a doorway it goes on to what is behind the door. It stops
shortly before a wall; one more turn of the wheel goes through the wall.

## Walking

The key **`` ` ``** begins, and the same key or **Esc** ends. It is left of the 1, or beside the left Shift on some keyboards. Walking is also in the menu **View**, on the wheel (**Q W**, with nothing selected) and in the
commander. The camera stays where you left it.

You begin **flying**. Nothing stops you: walls, floors and the ground let you through. Inside of something solid you see out.

| | Flying | On foot |
|---|---|---|
| W A S D | level, wherever you look | over the floor |
| Space | up | jump |
| Shift | down | |
| Space twice | on foot | flying |
| W twice, and hold it | faster | run |
| Wheel | speed, when no tool uses the wheel | speed |

**On foot** there is a floor, and walls stop you. Stairs and slopes up to 50 degrees are walked up without a jump. Over an edge you fall.
You push nothing, and nothing in the level changes. Where nothing is below you, the ground at a height of zero is a floor. Inside of something solid you come to the nearest free floor. With
none within 8 metres you go on flying, and the line at the bottom says why.

**With a mouse**, moving it looks around. The pointer is held in the middle of the view, where a small cross is. **With a touchpad** two
fingers look around and the pointer is free; Cmd with two fingers zooms while you fly.

Selecting and building go on as usual: what is at the cross, or at the free pointer, is what the tools mean. While something follows the
mouse the camera stands still and the mouse moves it. Only the keys that move you mean something else; what they did before is still in the
menus, the commander and the wheel. When a tool is at work, Esc gives that up first.

Every view remembers whether you walk in it. In a shared level the others see where you are, as always.

## For agents

`map-camera` reads and sets the camera of a view. In a 3D view its `target` is the point that the view turns around when nothing is selected.

`map-walk [mode] [--view] [--eyes] [--step] [--jump]` does the same: `map-walk OnFoot`, `map-walk Off`. It also sets how large somebody on foot
is, in metres: how high the eyes are (1.7), the highest step (0.45) and how high a jump goes (1.1). Fluint remembers these for the person. To
begin at a place, move the camera there first with `map-camera`. `map` says for each view whether somebody walks in it.

## For modules

`MapState.Walks` has the views that are walked through, `Walker` the size, `WalkSpeed` and `FlySpeed` the speeds. A tool needs to know
nothing about it: `Pointer` is where the cross is. A tool that takes the wheel still gets it.

`IInputManager.HeldAt` holds the pointer at a place: it is hidden and stays there, and `MouseMovementDelta` goes on telling how the mouse moves.
Whoever sets it must set it to null again.
