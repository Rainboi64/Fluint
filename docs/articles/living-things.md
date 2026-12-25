# Living things

A living thing is an object of a level that a [flow](flows.md) has grown, such as a tree. The level saves only the **recipe**: the flow, a seed, settings, and what it grows from. It never saves the pieces. The thing grows again when the recipe, the flow file or a box in it changes.

## Try it

Copy `samples/flows/tree.flow` into the folder `flows` of a project. Then, with a level open:

```
level-edit {"op": "grow", "flow": "tree", "position": [4,0,2], "seed": 3, "name": "oak"}
level-edit {"op": "set_growth", "objects": ["oak"], "settings": {"height": 9, "branches": 4}}
level-edit {"op": "change_piece", "object": "oak", "pieces": ["trunk/branch 1/branch 2"], "removed": true}
level-edit {"op": "set_growth", "objects": ["oak"], "new_seed": true}
level-describe oak
```

The tree gets higher, loses a branch and then becomes another tree, still without that branch.

`samples/flows` has more to copy and change: a snowflake of the same few boxes as the tree, ivy that creeps over walls, a fence that follows a line, and stones scattered in an area.

## In the map editor

| | |
|---|---|
| Paint many | [the brush](brush.md), key `P` |
| Plant one | drag a `.flow` file from the [Files panel](project-files.md#the-files-panel) into a view |
| Change it | select it. Details has the seed with a "New seed" button, the settings of the flow, and how far it has grown |
| Change how it grows | double click its `.flow` file: the [flow panel](flow-panel.md) shows it, and the tree grows again while you change it |
| Change one piece | double click it, or Alt+click, then "Change this piece" or "Remove" in Details. Details also says how many pieces grow on it |
| Make it ordinary | "Make plain blocks", in Details and in the menu |

A selected living thing shows its outline and its box, not the edges of every piece. After a double click one is [inside of it](edit-mode.md#inside-of-a-group), and each click chooses another piece. The chosen piece lights up, and what grows on it lights up a little weaker.

It grows in the background. The first time you see it coming; after a change the old form stays until the new one is ready. Growing is in nobody's undo list. Every change of the recipe or of a piece is one undo step.

## Operations

| Operation | |
|---|---|
| `paint` | a stroke of [the brush](brush.md) |
| `grow` | places one living thing, from a point, or from an `outline`, which is an area or, with `is_line`, a line. `on` names what it grows on |
| `set_growth` | another `seed`, `settings`, `flow`, `outline`, `height` or `on`. `unset` puts settings back to the defaults of the flow |
| `change_piece` | moves, turns, resizes or removes pieces, or gives them another material or a prefab |
| `bring_back_piece` | lets pieces grow as before |
| `make_plain` | turns it into ordinary blocks and copies of prefabs |

## Growing on other things

What one flow has made can be the ground for another, like a wire between two living things. A thing can grow on anything with a surface: blocks, copies of prefabs, groups, and other living things. The brush and `on` say what it is.

- **What is below grows first.** When it gets another form, everything on it grows again, and nothing else does. Another colour is no other form.
- **When what is below moves or turns, what is on it goes along**, in the same undo step and without growing again. A thing that stands on two only goes along when both move the same way, and grows again otherwise.
- **Nothing can grow on itself**, also not by way of others. That is refused with the reason, also when it comes from a file or from somebody else in a shared level.

**When something below is deleted, what was on it stays as it was**, and Fluint says that it is gone. Undo brings the link back. For this the level keeps every place that the flow had asked for, up to 2000 for each thing. So it looks the same after saving and opening, and when it grows again with another seed or setting, it goes on from the nearest place it knows. With more than 2000 places only a part of them is kept, and between those it can be a little different after opening.

`make_plain` ends the link for the thing itself. Copies made together stand on each other's copies, and a prefab keeps what is in it linked and remembers what is not.

## Changed by hand

A changed piece is an object of its own inside the living thing. It remembers the **name** of the piece, for example `trunk/branch 3/branch 1`, and only what was changed. So it stays changed when the thing grows again.

What grows on a piece goes along with it when it is moved, turned or removed. That goes by the name: `trunk/branch 3/branch 1` is on `trunk/branch 3`, and that is on the `trunk`.

- A piece further out that was moved by hand goes along too. A piece that was removed with its branch comes back with it.
- Resizing a piece resizes only that piece.
- A moved piece stays where it was put in the living thing, also when the rest grows to another height.

If nothing with this name grows any more, the change is **lost** but not deleted. Details, `level-describe` and `level-check` say so, and it counts again as soon as the piece is back.

## Writing a box

Boxes for growing send a `Space`: a place with full tilt, a size and a name. Its position is the middle of its underside, and it stands along its own Y axis. The box `piece` makes a block or a copy of a prefab that fills the space.

```csharp
[FlowNode("floors", "Cuts every space into floors.")]
[Reach(0)]
[In<Space>("in", "The buildings.")]
[Out<Space>("out", "The floors, the lowest first.")]
public sealed class Floors : FlowNode<Floors.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        foreach (var building in flow.Read<Space>("in"))
        {
            var number = 1;
            foreach (var floor in building.Slice(LevelAxis.Y, settings.Count))
            {
                flow.Send("out", floor.Named("floor", number++));
            }
        }
    }

    public sealed class Options
    {
        [Value("How many.", Min = 1, Max = 200)]
        public int Count { get; init; } = 3;
    }
}
```

**Name a piece after what it grows on**, as `Named` does: `floor 2/window 1` goes when `floor 2` is removed. **And name it by what it is**, and not by how many came before it. `floor 2` is still `floor 2` when a floor is added on top. Chance goes by the name too: `flow.Random(space.Id)` stays the same for `floor 2`. When several pieces come out with the same name, a warning says which box sends them.

Everything else in [Writing a box in C#](flows.md#writing-a-box-in-c) counts here too. A box that makes pieces itself has `[Grows]` and calls `flow.Change.Grow`.

These boxes begin with what a person has drawn: `grown-from` sends one space for all of it, `along` walks along a line or around an area, and `scatter` fills an area. All three already stand on what the thing grows on. The box `on` puts any space onto the nearest place there, and can turn it to stand on it or to lie along it.

In C#, `flow.On(point)` gives the nearest place with its direction, so it works on walls and ceilings too. `flow.On(point, up)` looks only straight above and below, and gives null past an edge. A flow does not know what kind of thing it is asking.

Other than that, a growing flow sees nothing of the level around it. It is one calculation without a clock, so boxes that need the beat are refused. `wait` only puts things in order, which is how a tree comes round to its next branches.

## When something is wrong

The last whole form stays when a flow is damaged, missing, or does not come to an end. Without one, the outline is shown as a placeholder. Details and `level-check` (rule `living`) say why, and name the box.

| Limit for one living thing | |
|---|---|
| pieces | 20 000 |
| time | 30 seconds |
| moments in the flow | 10 000 |

All living things of a level together may have 1 000 000 pieces. Things with the same flow, seed, settings and ground grow once and share their pieces, so a forest of eight kinds of trees needs hardly more memory than eight trees.

`file-move` and `file-delete` refuse to break a flow that a level grows something with. They do not know what is named *inside* of a flow, such as a material or a prefab.

`level-check` reports a living thing that grows into something else once, with the number of its pieces that do, and not once for every leaf.

## Together, and in files

- In a [shared level](multiplayer.md) only the recipe and the changes by hand travel, and everybody grows the same to the last bit. Whoever does not have the flow in their project sees the placeholder and is told which file is missing.
- Exports wait until everything is fully grown.
- [Prefabs](prefabs.md) can contain living things. A piece can be a copy of a prefab, but not of one with living things in it.

## Parts

| In `Fluint.Layer` | |
|---|---|
| `Grown`, `GrownFrom` | the recipe |
| `GrownOn`, `GrownOnGone` | what it grows on, and what is kept of that when it was deleted |
| `ISurfaces` | the outside of things, to stand on. A new kind of surface only has to be added there |
| `ByHand`, `PieceMaterial` | a changed piece |
| `IGrower` | grows in the background. Implemented in `Fluint.Growing` |
| `LevelDocument.Growths` | what has grown: pieces, progress, problem, and what became of every change by hand (`ChangeState`). Plain data, so it stays when the grower is replaced while Fluint runs |
| `IGrowthCalculator` | works out a flow without a level |
| `Space`, `PieceName` | what is on the wires |

Whoever draws, clicks or exports asks `document.PiecesOf(entity)`, as for copies of prefabs.
