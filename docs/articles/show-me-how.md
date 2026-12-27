# Show me how

Ask how something is done, and Fluint shows it: with the real tools and the real keys, slowly enough to follow. Then it is your turn.

## Try it

1. Press **Cmd+K** (Ctrl+K on Windows and Linux) and write a question, such as `how do I cut a door into a wall?`
2. The answer is there at once, in one or two sentences. Often that is enough.
3. **Show me**, or Enter, plays it. **Just do it**, or Shift+Enter, begins the same in your own level with what you have selected. It is only there when that is possible now.

You need not write a whole question. `door?` finds the same.

## What you see

![A door is cut into a wall, with the keys and a sentence below](images/show-me-how.png)

- An **example** of its own. Your level is not touched: it is not even open for changes meanwhile, and comes back as you left it, with the same tool, the same selection and the same views.
- A **plate** at the bottom, with the keys of the step, large, and one sentence. They are your keys: somebody who has changed them sees their own. A number is one key there.
- A **pointer** with the name of whoever shows it.

**Any key or click stops it**, and does nothing else.

It also works from the [start screen](start-screen.md), before anything is open. That goes out of the way meanwhile and is there again afterwards.

When it is over, what it did is taken back and it is **your turn** in the same example. The place to point to is marked, and a dashed line shows where a drag goes. Do it in whatever way you like: Fluint
notices what was done, not which keys you took.

| | |
|---|---|
| Do it for me | does the next step only |
| Show me again | plays it once more |
| Back to my level | ends it |

## What there is

Cut a door into a wall. Round the edges of a block. Repeat something along a line, or in a circle. Mirror something. Make one block out of several. Pull a face out. Give something an exact size. Line two
things up. Put a material on something. Change only one part of a block. Use the same thing in many places. Look at the level from the top. Cut a view open. Find many things and select them.

For everything else the last row in the search asks the [agent](commander.md#ask-the-agent).

## For agents

`showings` lists what there is, and `showings map.door` gives all of one as JSON. `show` asks the person whether they want to see something: one of those by its id, or one that the agent has written:

```json
{
  "title": "Make a step in front of the door",
  "answer": "Draw a block on the ground and pull it up a little.",
  "stage": {"operations": [{"op": "create_box", "name": "wall", "min": [-2,0,-0.25], "max": [2,2.5,0]}], "room": 0.3},
  "steps": [
    {"says": "Take the block tool.", "at": [-0.5,0,0.5], "does": "create_box"},
    {"says": "Draw the step on the ground.", "at": [-0.5,0,0.5], "hand": "drag", "to": [0.5,0,1]},
    {"says": "Type how high it is.", "types": "0.2"},
    {"says": "Enter keeps it.", "does": "done"}
  ]
}
```

It only plays when the person says yes, in an example as well, and what it clicks is never an answer of the person to a question about rights.

## Something to build, step by step

A showing can also be a **build**: the person makes something in a level of their own, and keeps it. The first one is the small house, see [the start screen](start-screen.md#the-first-build). It is a
build as soon as its steps have a **goal**.

```json
{
  "title": "Build a table",
  "answer": "A top and something that holds it.",
  "then": "That is your table.",
  "steps": [
    {"says": "Draw the foot, and type how high it is.", "goal": {"sign": "thing", "name": "foot", "least": [0.4,0.4,0.4]},
     "parts": [
       {"says": "Take the block tool.", "does": "create_box"},
       {"says": "Draw it on the ground.", "at": [-0.5,0,-0.5], "hand": "drag", "to": [0.5,0,0.5]},
       {"says": "Type how high it is.", "types": "0.75"},
       {"says": "Enter keeps it.", "does": "map.build"}]},
    {"says": "Draw the top on it, and type how thick it is.", "goal": {"sign": "cover", "of": "foot"},
     "parts": [
       {"says": "Take the block tool.", "does": "create_box"},
       {"says": "From corner to corner.", "spot": {"of": "foot", "part": [0,1,0]}, "hand": "drag", "to_spot": {"of": "foot", "part": [1,1,1]}},
       {"says": "Type how thick it is.", "types": "0.25"},
       {"says": "Enter keeps it.", "does": "map.build"}]}
  ]
}
```

- **Nobody plays it first.** The person begins at once. **Do it for me** does one step in their level, **Show me** plays one step in a copy, and **Leave** ends it. What was built stays.
- **`goal` says what has to be there**, not how it was made. So another tool, another size or an agent are all fine, and a step that is done already is skipped. Undo goes back a step. A step that is done stays
  done, also when something is put into the door later.
- **`name`** gives what was found a name. Later steps say `of`, and put the hand there with `spot`: `{"of": "room", "part": [0.5,0,1], "by": [0,2,0]}` is the middle of the southern lower edge of the box around it,
  and two metres up. So the hand draws the door on the wall that is there.
- **`parts`** are what the hand does. They are steps as in every showing, and only they have keys and places.
- **`repeats`** does the parts again as long as something is missing, and `{"of": ""}` is the next thing that does, such as a wall without a material.
- **`sample`** is the id of a [sample](start-screen.md#for-modules) that it is built in. Without it, it is built in the level that is open. **`invites`** puts a line on the start screen.

| Sign | is there when |
|---|---|
| `thing` | something was made that is at least as large as `least` |
| `space` | there are walls all around a place, whatever they are made of |
| `opening` | one can look out through the walls of the space `of`, `count` times. `least` is the width and height, `above` and `below` say how high above the floor it may begin |
| `cover` | something else lies over most of `of`. A flat ceiling is part of a space, and does not count |
| `material` | most parts of `of` have a material |
| `look` | the 3D view has the look `look` |

Only what was made since the beginning counts. Closing Fluint ends a build. The level is there the next time, and nobody asks whether to go on.

## For a module

A module brings showings with one class:

```csharp
public sealed class RopeShowings : IShowingSource
{
    public IReadOnlyList<Showing> Showings =>
    [
        new("rope.hang", "Hang a rope between two posts", "Take the rope tool and drag from one post to the other.",
        [
            new ShowingStep("Take the rope tool.") { Does = "map.tool.rope" },
            new ShowingStep("Drag from post to post.") { At = new(-1, 2, 0), Hand = ShowingHand.Drag, To = new(1, 2, 0) }
        ])
        {
            OtherWords = "cable line tie", Begins = "map.tool.rope", Then = "Drag from one thing to another.",
            Stage = new ShowingStage("""[{"op":"create_box","min":[-1.1,0,-0.1],"max":[-0.9,2,0.1]},{"op":"create_box","min":[0.9,0,-0.1],"max":[1.1,2,0.1]}]""")
        }
    ];
}
```

- **A step names what it does and never a key.** `Does` is the id of a slice on the [wheel](wheel.md), of a line in a menu, or the name of a key binding. The keys are looked up in `IPanelHost.ActionsOf`
  when the step begins: the way over the wheel, because there one sees where it is, and in the middle of something the key alone. `Presses` is only for keys that nobody can change, such as Enter in a field.
- Within a step the order is always the same: the pointer goes to `At`, then `Does`, `Types`, `Presses`, the `Hand`, and `Scrolls`.
- `At` and `To` are places in the example. Choose some that can be seen from where the view looks, see `ShowingStage.From`.
- One short sentence for each step. The keys stand above it.
- Play it in a test, from beginning to end: `ShowingTests` does that with all that Fluint brings, and then does the same as the person in their turn.

## How it works

| | |
|---|---|
| `IInputScript.Lead` | gives somebody the mouse and the keyboard for a while, one frame after the other. The window cannot tell it from a hand, so every tool really runs. The first click or key of the person ends it |
| `MapState.Stage` | a level that the editor shows instead of the current one. It is in no list and nobody saves it. Commands, agents and others who share the level go on in the real one |
| `OverlayPlace.IsGlass` | a panel over the whole window that can only be seen: the pointer and the marks |
| `KeyDrawing` | draws keys on a canvas, here and everywhere else |

While it plays, `Fluint.Showings` writes down what is different after each step: the tool, what is selected or picked, the view, and the names of the undo steps. In the turn of the person it compares the same. So
nobody has to write down when a step is done.

An example is a [copy](levels.md) of a level, and an operation that would also change a file is refused in it. A step that is about the files of the person is refused too.
