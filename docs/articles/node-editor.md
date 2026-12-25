# The node editor

Boxes with wires between them, for any panel. It is a control like a list or a slider: `IPanelUi.Nodes`. It knows nothing of what the boxes mean. The [script panel](script-panel.md) is drawn with it.

```csharp
private readonly NodeView _view = new();   // what is seen and selected. Keep it.
private NodeGraph _graph = ...;            // never changes. Make a new one when something is different.

public void Draw(IPanelUi ui)
{
    foreach (var action in ui.Nodes("drawing", _graph, _view))
    {
        switch (action)
        {
            case NodeConnected connected: Connect(connected.Wire); break;
            case NodeMoved moved: Move(moved.To); break;
        }
    }
}
```

**It only says what a person wants.** It gives back a list of `NodeAction`, and the drawing changes when the next graph is different. So a change can be refused, undone, or come from somebody else, and there is only one truth. While a box is dragged the control shows it at the mouse, and says once, at the end, where it was put.

## The graph

| | |
|---|---|
| `NodeBox` | an id, a title, a place, pins on both sides. `Look` is plain, a start or one with an inside in the main colour, a quiet one that only works something out, or a pill for a single value |
| `NodePin` | a label and a colour. With `IsOrder` it is an arrow for what comes next. With a `Value` one can type right there while no wire leads to it: any [described value](materials.md) |
| `NodeWire` | from an output to an input. It has the colour of the pin where it begins |
| `NodeFrame` | a comment behind some boxes, which takes them along when it is moved |
| `NodeProblem` | what is wrong, written at the box |
| `WhyNot` | why a wire cannot go somewhere. Shown while it is held there |

## What it says

`NodeConnected` (also with the wire that was there before), `NodeCut`, `NodeMoved`, `NodeResized`, `NodeTyped`, `NodeSelected`, `NodeOpened` for a double click, and `NodeOrdered` for keys such as copy, paste and undo. Three of them ask for a menu:

- `NodePulled`: a wire was let go on nothing. Offer what fits there.
- `NodeWanted`: Space, or a double click on nothing.
- `NodeAsked`: the right mouse button.

`NodeView.Pointer` is where the mouse was last, for what comes from a key or from the [wheel](wheel.md).

## While something runs

The last argument is a `NodeLive`: the wires that were used, a short text for an output, and the boxes that somebody else has just changed, which glow. It is not part of the graph, so nothing has to be worked out anew on every frame.

## Order

`NodeOrderly.Tidy` gives places from left to right: what comes later is further right, and what only works something out is to the left of what needs it. `NodeShape` says how large a box is and where its pins are.

## Agents

In `panel-read` every box is a row with its values as fields, for example `drawing.catch.of`. Selecting and typing work with `panel-press` and `panel-set`. Wires are not there: whoever has a graph has commands for them.

## Speed

Only what is in sight is drawn. With 300 boxes and all of them in sight, a frame takes 0.6 ms on an Apple M4 in a debug build. In the script panel, one change to such a script takes about 30 ms, once: checking it, writing the file and making the drawing again.
