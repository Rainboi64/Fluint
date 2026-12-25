# Living things

A living thing is an object of a level that a [script](scripts.md) has grown, such as a tree. The level saves only the **recipe**: the script, a seed, settings, and what it grows from. It never saves the pieces. The thing grows again when the recipe, the script or a box in it changes.

## Try it

Copy `samples/scripts/leafy-tree.script` into the folder `scripts` of a project. Then, with a level open:

```
level-edit {"op": "grow", "script": "leafy-tree", "position": [4,0,2], "seed": 3, "name": "oak"}
level-edit {"op": "set_growth", "objects": ["oak"], "settings": {"Height": 9, "Branches": 4}}
level-edit {"op": "change_piece", "object": "oak", "pieces": ["trunk/branch 1/branch 2"], "removed": true}
level-edit {"op": "set_growth", "objects": ["oak"], "new_seed": true}
level-describe oak
```

The tree gets higher, loses a branch and then becomes another tree, still without that branch.

`samples/scripts` has more to copy and change: a simple `tree`, a `snowflake`, `ivy` that creeps over walls, a `fence` that follows a line, and `stones` scattered in an area.

## In the map editor

| | |
|---|---|
| Paint many | [the brush](brush.md), key `P` |
| Plant one | drag a `.script` file from the [Files panel](project-files.md#the-files-panel) into a view |
| Change it | select it. Details has the seed with a "New seed" button, the settings of the script, and how far it has grown |
| Change how it grows | double click its `.script` file: the [script panel](script-panel.md) shows it, and the tree grows again while you change it |
| Change one piece | double click it, or Alt+click, then "Change this piece" or "Remove" in Details. Details also says how many pieces grow on it |
| Make it ordinary | "Make plain blocks", in Details and in the menu |

A selected living thing shows its outline and its box, not the edges of every piece. After a double click one is [inside of it](edit-mode.md#inside-of-a-group), and each click chooses another piece. The chosen piece lights up, and what grows on it lights up a little weaker.

It grows in the background. The first time you see it coming; after a change the old form stays until the new one is ready. Growing is in nobody's undo list. Every change of the recipe or of a piece is one undo step.

## Operations

| Operation | |
|---|---|
| `paint` | a stroke of [the brush](brush.md) |
| `grow` | places one living thing, from a point, or from an `outline`, which is an area or, with `is_line`, a line. `on` names what it grows on |
| `set_growth` | another `seed`, `settings`, `script`, `outline`, `height` or `on`. `unset` puts settings back to the defaults of the script |
| `change_piece` | moves, turns, resizes or removes pieces, or gives them another material or a prefab |
| `bring_back_piece` | lets pieces grow as before |
| `make_plain` | turns it into ordinary blocks and copies of prefabs |

## Growing on other things

What one script has made can be the ground for another. A thing can grow on anything with a surface: blocks, copies of prefabs, groups, and other living things. The brush and `on` say what it is.

- **What is below grows first.** When it gets another form, everything on it grows again, and nothing else does. Another colour is no other form.
- **When what is below moves or turns, what is on it goes along**, in the same undo step and without growing again. A thing that stands on two only goes along when both move the same way, and grows again otherwise.
- **Nothing can grow on itself**, also not by way of others. That is refused with the reason, also when it comes from a file or from somebody else in a shared level.

**When something below is deleted, what was on it stays as it was**, and Fluint says that it is gone. Undo brings the link back. For this the level keeps every place that the script had asked for, up to 2000 for each thing. So it looks the same after saving and opening, and when it grows again with another seed or setting, it goes on from the nearest place it knows. With more than 2000 places only a part of them is kept, and between those it can be a little different after opening.

`make_plain` ends the link for the thing itself. Copies made together stand on each other's copies, and a prefab keeps what is in it linked and remembers what is not.

## Changed by hand

A changed piece is an object of its own inside the living thing. It remembers the **name** of the piece, for example `trunk/branch 3/branch 1`, and only what was changed. So it stays changed when the thing grows again.

What grows on a piece goes along with it when it is moved, turned or removed. That goes by the name: `trunk/branch 3/branch 1` is on `trunk/branch 3`, and that is on the `trunk`.

- A piece further out that was moved by hand goes along too. A piece that was removed with its branch comes back with it.
- Resizing a piece resizes only that piece.
- A moved piece stays where it was put in the living thing, also when the rest grows to another height.

If nothing with this name grows any more, the change is **lost** but not deleted. Details, `level-describe` and `level-check` say so, and it counts again as soon as the piece is back.

## Writing a script that grows something

It begins with one of these events, and may have several of them:

| Event | Gives |
|---|---|
| `grow-from-point` | a place, already on what the thing grows on |
| `grow-from-line` | the points of the line |
| `grow-from-area` | the corners of the area |
| `grow-from-volume` | the corners, and the height |

Every `make-block` makes a piece. With `prefab`, the piece is a copy of that prefab. This one builds a tower of floors:

```json
{"fluint_script":1,"about":"A tower."}
{"variable":"Floors","type":"whole","default":3,"setting":true,"min":1,"max":200}
{"name":"ground","box":"grow-from-point","then":"floors"}
{"name":"how many","box":"get:Floors"}
{"name":"floors","box":"repeat","from":{"times":"how many"},"then":{"each":"floor"}}
{"name":"before","box":"minus","from":{"a":"floors.number"},"set":{"b":1}}
{"name":"how high","box":"times","from":{"a":"before"},"set":{"b":4}}
{"name":"place","box":"go","from":{"from":"ground.place","up":"how high"}}
{"name":"floor","box":"make-block","from":{"at":"place"},"set":{"long":4,"thick":8}}
```

**The names of the pieces** come from the boxes and from the round of the loop: `floor 1`, `floor 2`. See [Making things](scripts.md#making-things). What is changed by hand is found by them, so **name a piece by what it is**, and not by how many came before it. `floor 2` is still `floor 2` when a floor is added on top. When something can be added in the middle, give the rounds names with `called` of `for-each`. When several pieces come out with the same name, a warning says which box makes them.

These boxes help to find places:

| Box | |
|---|---|
| `points-along` | places along a line or around an area, all equally far apart. With `corners` every corner gets one |
| `points-in-area` | scattered in an area, one in every square. Those that are still inside stay where they are when the outline changes |
| `square-name` | what the square of such a place is called, for `called`, so that a stone keeps its name too |
| `on-surface` | the nearest place on what the thing grows on, also on walls and ceilings. It can stand on it, or `lie` along it. `found` says when there is none, past an edge |
| `look-at`, `turn`, `go`, `box-around` | for the way from one place to another |

A list box with chance in it, such as `points-in-area`, belongs in front of the loop. Read inside of the round, it is worked out again in every round, with another chance each time.

Other than what it grows on, such a script sees nothing of the level around it. It is one calculation without a clock, so events that come again and again never happen in it.

## When something is wrong

The last whole form stays when a script is damaged, missing, or does not come to an end. Without one, the outline is shown as a placeholder. Details and `level-check` (rule `living`) say why, and name the box.

| Limit for one living thing | |
|---|---|
| pieces | 20 000 |
| time | 30 seconds |
| moments in the script | 10 000 |

All living things of a level together may have 1 000 000 pieces. Things with the same script, seed, settings and ground grow once and share their pieces, so a forest of eight kinds of trees needs hardly more memory than eight trees.

`file-move` and `file-delete` refuse to break a script that a level grows something with. They do not know what is named *inside* of a script, such as a material or a prefab.

`level-check` reports a living thing that grows into something else once, with the number of its pieces that do, and not once for every leaf.

## Together, and in files

- In a [shared level](multiplayer.md) only the recipe and the changes by hand travel, and everybody grows the same to the last bit. Whoever does not have the script in their project sees the placeholder and is told which file is missing.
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
| `IGrowthCalculator` | works out a script without a level |
| `PieceName` | the name of a piece, and what it is on |

Whoever draws, clicks or exports asks `document.PiecesOf(entity)`, as for copies of prefabs.
