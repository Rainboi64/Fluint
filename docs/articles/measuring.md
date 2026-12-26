# Measuring

Three things help to put something exactly where it belongs: the mouse catches what is there, guides are lines that one draws to snap to, and dimensions say
how far things are apart.

## Snapping to what is there

Whoever draws, moves or pulls something near one of these places gets exactly that place. A small mark shows it, and a word says what it is.

| | |
|---|---|
| corner | also the ends of lines, and points such as lamps |
| middle | of an edge |
| centre | of a face, a circle or an arc |
| crossing | where two lines cross; in a flat view also where they only seem to |
| edge | anywhere on it, and the grid still says where along it |
| along, square | in line with an edge at the point where a line began, or at a right angle to it |
| guide | on one, or where an edge meets it |

It comes before the grid. In 3D only what can be seen is caught. **Cmd/Ctrl** switches all snapping off as long as it is held. **View > Snap to objects**
switches only this off, and `map-snap` does the same for an agent.

## Guides

A guide is a line or a plane without end that is only there to snap to. **Y** takes the tool:

| You | |
|---|---|
| drag away from an edge | a line beside it |
| drag away from a face | a plane beside it |
| drag away from a guide | another one beside that |
| drag from a point to another | a line through both |
| click the middle of something round | its axis |

Scrolling and digits say how far. A click instead of a drag does the same with the button free: the guide follows until the next click.

Guides are things in the level: they are saved, shared and undone. A click selects one, dragging moves it, Delete deletes it. **View > Guides** hides all of
them, and **View > Delete all guides** deletes them. They are never in finished pictures or exports, and the size of the level does not count them.

## Dimensions

**D** takes the tool. On the [wheel](wheel.md) **Measure** is behind Duplicate, `Q D D`, when something is selected. There is nothing to choose first: what the mouse is over decides
what is measured.

| Click | shows |
|---|---|
| an edge | its length |
| something round | its diameter, or the radius of an arc |
| two points | the distance; with the line pulled out beside both of them only the part across or up |
| a point and an edge or a face | the distance at right angles |
| two edges or faces | the distance when they are parallel, otherwise the angle |

Then the line follows the mouse, and a click puts it there. It keeps in line with other dimensions near it. After two points the next click goes on from the
last one in the same line, so a chain is one click each.

A dimension holds on to the corners, edges and faces themselves. When they move, the number follows, also while a machine runs. When what it held on to is
deleted, it stays where it was, red and with **?**; drag its red dot to something else, or delete it. The panel Details says what it holds on to and which
part of the distance counts.

They are in all views for working and never in a finished one. A flat view leaves out those it would see from their thin side. **View > Dimensions** hides them.

## For agents

```
level-edit {"op": "create_guide", "object": "wall-1", "edge": [0, 1], "by": 0.6, "towards": [0, 1, 0]}
level-edit {"op": "create_guide", "at": [0, 0, 0], "facing": [1, 0, 0], "name": "axis A"}
level-edit {"op": "create_dimension", "from": {"object": "wall-1", "edge": [0, 1]}}
level-edit {"op": "create_dimension", "from": {"object": "wall-1", "corner": 3}, "to": {"object": "roof", "face": 2}, "way": "front"}
level-edit {"op": "set_dimension", "dimension": "length", "aside": [0, 0, 1.5]}
level-measure
level-measure --from {"object":"wall-1","corner":3} --to {"at":[0,0,0]}
map-snap --guides Off --dimensions On
```

`level-measure` without places lists every dimension with its number, and says which have lost something. With places it only measures.
`set_guide` and `delete_guides` do the rest; `translate`, `rotate`, `duplicate` and `delete` work as on everything else.

## For modules

- `IMapContext.Catch` finds what there is to catch near a point, and `Caught` says that a tool has used it. `CatchOptions` say what does not count and where
  the point has to be, for example on a line or in a plane.
- A class that implements `ICatchSource` has more places to catch. The guides are one.
- `IDimensions` in `Fluint.Layer.Measuring` says what a dimension shows. It keeps nothing and never changes a level.
