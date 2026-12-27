# Notes on problems

Fluint looks at the level while you build. When something is wrong with an object, a small note stands at it: one sentence, and one button when there is a good repair.

![One problem, an overlap, and many](images/problems.png)

| What is wrong | The button |
|---|---|
| a solid is inside out, or some of its sides are | **Turn it out** |
| a solid is open, because a side is missing | **Close it**, when the opening is flat or has at most four corners |
| two equal objects are in the same place | **Remove one**: the newer one goes |
| two objects overlap | none, because this is often meant |
| a side has no area or crosses itself, or more than two sides meet at an edge | none |

- A repair is one undo step.
- **On purpose** says that it is meant. The problem is then quiet for everybody. This is saved with the level, and undo takes it back.
- The cross only closes the note. The problem is still counted.
- Thin lines show which object is meant.

## Never in the way

- A note comes when your hand is still. It does not come while you drag, draw, walk or work in Edit mode.
- It is only about what you have just done. Older problems are counted in one line at the bottom of the 3D view: *1 problem, 12 overlaps*. A click on it leads to the next one. The view moves only when the object cannot be seen well.
- Overlaps never open a note by themselves. When there is nothing else, the line is quieter.
- The menu View has **Notes on problems** to switch them off. The key is `map.problems`, which has none until you give it one.

What is hidden is not looked at. A thin sheet, such as a flag or a leaf, is open and nothing is missing, so it has no note. What is wrong inside of a prefab is said when you open the prefab.

## For agents

```
level-check                                          says the code and the repairs of each problem
level-repair duplicate --objects crate               does the first repair, as one undo step
level-accept overlap --objects wall beam-1           these two overlap on purpose
level-accept overlap --objects roof                  all overlaps of what is in this group
level-accept overlap --all                           all in the level
level-accept overlap --objects roof --undo           not on purpose after all
level-check --accepted                               what was accepted
map-snap --problems off                              no notes for the person at the screen
```

The operations behind it work in `level-edit` too: `turn_out`, `close_solid` and `accept_problem`.

```json
{"op": "turn_out", "objects": ["crate"]}
{"op": "close_solid", "objects": ["crate"], "material": "wood"}
{"op": "accept_problem", "problem": "overlap", "objects": ["wall", "beam-1"]}
```

`turn_out` is not `flip`. It turns only what is wrong; `flip` makes a right box a room that is seen from inside.

## A repair of your own

A repair is ordinary operations. A module that has a class with `ILevelRepair` is found by itself.

```csharp
public sealed class RemoveOne : ILevelRepair
{
    public IReadOnlyCollection<string> Codes => ["duplicate"];

    public IEnumerable<LevelRepair> Find(LevelDocument document, LevelFinding finding)
    {
        yield return new LevelRepair("remove_one", new LocalText("repair.remove_one", "Remove one"),
            LevelJson.Serialize(new { op = "delete", objects = new[] { finding.About[1].ToString() } }));
    }
}
```

It may be wrong. `ILevelChecker` tries each repair on a copy of the level. It is offered only when the problem is gone afterwards and no new one has come. A new overlap does not count, because overlaps are often meant.

A rule shows notes when `IsForNotes` is true. It is then about one object or two that are close together, and it begins at `LevelRuleContext.ToCheck` or `Neighbours`. What it finds has a `Code`, the objects in `About`, and a `Short` sentence. A `yield return null` after everything that may take a while is a pause. `IsOftenMeant` makes it one that is only counted.

## How it stays quick

- `LevelFollower` keeps a second copy of the level. On the thread of the picture it only reads the objects that have changed, for about 0.4 ms in each picture. The first time that is the whole level, in many pictures.
- Everything else goes through [`IBackground`](browser.md#how-it-works) in short pieces. A rule says with `yield return null` where a pause fits. In a page, which has only one thread, a picture is drawn there.
- After a change, only the changed object and what is near it are looked at again. A shape is prepared once and then compared with all its neighbours.
- When nothing changes, nothing is done.

The option `--notes` of the speed tool measures it, see `tests/Fluint.Editor.Map.Speed/README.md`. On an Apple computer:

| | 20,000 blocks | Sponza courtyard | Sponza in a page, interpreted |
|---|---|---|---|
| all of the level, beside the picture | 1.7 s | 0.3 s | 2.4 s |
| the longest piece of it | 10 ms | 5 ms | 14 ms |
| one object moved | 1 to 2 ms | 1 to 3 ms | 0.3 s for all plants together |

The very first time after the program has started, two or three pictures take up to 7 ms more, because the code is compiled then.

## The samples

No sample has a problem, and `NoSampleHasAProblem` in `tests/Fluint.Levels.Tests` keeps it so. When you change one: look at what `level-check` finds, repair what is wrong, and use `level-accept` for what overlaps on purpose.
