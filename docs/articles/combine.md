# Combining blocks

Several blocks become one shape: **join** makes one block of them, **overlap** leaves only what all of them share, and **subtract** takes some
away from another.

## By hand

Select two blocks or more and press **Cmd+J**, or Ctrl+J. The result is there at once, with thin lines where the blocks were.

| You | |
|---|---|
| scroll | join, overlap, and then each block without the others |
| Shift and click a block | one more, or one less |
| click, or Enter | takes it, as one undo step |
| right click, or Esc | everything is as it was |

The view can be moved meanwhile. With one block selected, or none, the tool first asks for the others: click them.

The same is in the menu Object and in the panel Details as Join, Overlap and Subtract, and on the [wheel](wheel.md) behind Cut
when several blocks are selected (`Q C J`). While the tool is in use, Details shows what it does, and **Keep**, which leaves the other blocks where they are. The keys are
`map.tool.combine`, and `map.join`, `map.overlap` and `map.subtract`, which have none until you give them some.

## As operations

```json
{"op": "join", "objects": ["wall", "pillar"]}
{"op": "overlap", "objects": ["ball", "box"], "keep": true}
{"op": "subtract", "objects": ["wall"], "with": ["pipe"]}
```

- The first object keeps its name, its place in groups and the ids of its faces. The others are deleted. With `keep` they stay, and an overlap
  becomes a new object, called `ball.overlap`.
- `subtract` without `objects` cuts everything that the solids in `with` touch. It also cuts boxes and [outlines](levels.md#holes).
- A group stands for the blocks in it.
- Every face keeps its material and its image, and the image stays in its place. The walls of a hole have the most common material of the block, or `material`.
- What a [joint](machines.md) held on to is now the joined block. A joint between two blocks that become one is deleted, with a warning.
- When the result is in several pieces, they are called `wall`, `wall.part-2` and so on, with a warning.

The result is a closed block like any other, for Edit mode, holes, machines and export.

## What is refused

Nothing is changed then, and the answer says why.

| Code | |
|---|---|
| `apart` | blocks to join do not touch with a side. An edge or a corner is not enough |
| `misses` | blocks share no space, or there is nothing to take away |
| `not_closed` | a block is open somewhere, so nobody can say what is inside |
| `too_few` | there is only one block |
| `cannot_join`, `cannot_overlap`, `cannot_cut` | parts would hang together only by a line or a point, a block goes through itself, or the result did not pass the check below |

## How it works

`ISolidCombiner` does all three, and the holes of the block tool too. There is no second way beside it.

1. Every face is cut where the surface of another solid meets it. Points that belong together are one point for both solids.
2. Each piece is outside of the other solids, inside, or on their surface, looking the same way or the opposite way.
3. The operation says which pieces stay. Join: those outside. Overlap: those inside. Subtract: those outside, and the inside ones of what is taken
   away, turned around. Where two faces lie in one plane, one of the two pieces stays, or none.
4. Pieces of one face are put together again: an edge that two of them share cancels out. So a face that nothing touched stays as it was, with
   its id. When joining, faces of different blocks that continue each other and look the same become one.
5. A face can now have a hole, but a face is one closed outline. So the outline gets a **bridge**: it goes in to the hole, around it and back
   along the same line. `Solid.Loops` takes a face apart into its outline and holes again, `SolidTopology` does not count bridges as edges and
   pictures do not draw them.
6. The result is checked: closed, no new problems, and its volume is what the pieces say. If not, it is tried again with points taken as
   the same only when they are closer together, and at last refused. Nothing is combined a little wrong.

A bent face is cut along the crease that it is drawn with.
