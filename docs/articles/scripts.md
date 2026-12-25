# Scripts

A script is a program that is drawn: boxes joined by wires. It can make and move objects, fill the space of a level with cells that influence each other, or grow a living thing. All of these are the same language. Only the box where they begin is different.

**White wires are order, coloured wires are values.** A box with a white wire does something, and then the next one does. A box without one only calculates, whenever somebody needs its result.

> Scripts are going to replace [flows](flows.md). Until everything is moved over, both work side by side. A person draws scripts in the [script panel](script-panel.md). A script cannot be put on an object yet.

```
script-boxes                    what a script can be built of
file-write scripts/life.script ...
script-check life               what is wrong with it
script-start life               play it on the open level
script-status                   how it is doing, and what its variables are now
script-step, script-pause, script-play, script-change, script-restart, script-stop
level-edit {"op": "grow", "flow": "tree.script", "position": [4,0,2]}
```

## Three examples

They are in `samples/scripts`. Copy them into the folder `scripts` of a project.

### Fire

A grid of cells in space. Every cell has two variables of its own, `Fire` and `Fuel`. On each beat, every cell does this:

```
Every cell ──▶ If Fire ──yes──▶ If chance 0.12 ──yes──▶ Set Fire off ──▶ Set Fuel off
                      └──no───▶ If all of          ──yes──▶ Set Fire on
                                  Fuel
                                  any cell beside it has Fire
                                  chance Catch
```

In the file, one line is one box:

```json
{"variable":"Catch","type":"number","default":0.35,"setting":true,"min":0,"max":1}
{"variable":"Fire","type":"truth","per":"cell"}
{"name":"beat","box":"every-cell","then":"burning"}
{"name":"burning","box":"if","from":{"is":"fire"},"then":{"no":"can catch","yes":"dies"}}
{"name":"fire","box":"get:Fire"}
{"name":"burns out","box":"chance","set":{"of":0.12}}
```

### The Game of Life

```
Every cell ──▶ Set Alive to: any of ( 3 cells beside it are alive,
                                      all of ( Alive, 2 cells beside it are alive ) )
           ──▶ If Alive ──yes──▶ Show a block
```

### A tree

It has a function of its own, `Branch`, which calls itself.

```
Grow from a point ──▶ Branch (Place, Length, Steps left)

Branch ──▶ Make a block ──▶ If Steps left more than 0 ──yes──▶ Repeat 3 times
                                                                 └─each time─▶ Branch ( top of the block, turned by 120° × Number and tilted by 35°,
                                                                                        Length × 0.7, Steps left − 1 )
```

## The file

`scripts/<name>.script` is text, one JSON object in each line, in a fixed order, so that Git shows what was changed. The first line is about the script, then come variables, functions, and boxes.

| First line | |
|---|---|
| `fluint_script` | the version of the form |
| `about` | what it does |
| `beat` | seconds between two beats, 1 when it is not there |
| `grid` | for cells: `size` (to the east, up, to the south), `at` (the lowest corner), `cell` (metres), `edge` (`empty`, or `wrap`: what leaves on one side comes in on the other) |

| Variable | |
|---|---|
| `variable`, `type` | the name, and one of the [types](#types) |
| `per` | nothing for one value for the whole script; `cell` for one in every cell; `run` for one that every run of an event or a function has for itself |
| `default` | what it starts with |
| `setting` | whether it can be set from outside, as with `script-start --settings`, with `min`, `max` and `about` |

| Function | |
|---|---|
| `function`, `about` | its name, and what it does |
| `takes`, `gives` | lists of inputs and outputs, each with `name`, `type`, `default` and `about` |

| Box | |
|---|---|
| `name` | unique in the script, or in its function |
| `in` | the function it belongs to |
| `box` | what it is, see below |
| `set` | values that are typed on inputs |
| `from` | wires into inputs: the name of a box, and its output if it has more than one: `"wood.top"` |
| `then` | the white wire to the next box, or for a box with several, `{"yes":"light","no":"wait"}` |
| `at` | its place in the drawing |

An input that has neither `set` nor `from` has its default. **Every setting of a box is an input**, so everything can be typed or come from a wire.

| `box` | |
|---|---|
| `times` | an operation of the language or a box from a module, see `script-boxes` |
| `get:Fire`, `set:Fire`, `increase:Fire` | read a variable, set it, or add to it |
| `call:Branch` | a function of this script |
| `scripts/shapes.script:Arch` | a function of another script. It has only what its inputs bring: it cannot use the variables of its script |
| `function`, `return` | inside of a function: where it begins, with an output for everything that it takes, and what it gives back |

## Types

| `type` | |
|---|---|
| `truth` | yes or no |
| `number` | any number |
| `whole` | a whole number. It fits wherever a number does; the other way round it is rounded |
| `text` | |
| `color` | `"#a9774a"` |
| `place` | a position and how it is turned: `[east, up, south]`, and three more numbers for degrees |
| `block` | an object of the level |
| `cell` | a cell of the grid. It fits where a place is wanted, and so does a block |
| `list of number` | a list of any of these |

`ScriptTypes` in `Fluint.Layer.Scripts` has all of them, with their colours. It is the only place that has.

## Where it begins

| Event | |
|---|---|
| `start` | once |
| `beat` | on every beat, or with `every` after that many seconds. The first one is one beat after the start |
| `every-cell-at-start`, `every-cell` | the same for every cell of the grid |
| `every-block-at-start`, `every-block` | the same for every object of the level |
| `grow-from-point`, `-line`, `-area`, `-volume` | for [living things](living-things.md) |

A script can have many of them, also the same one several times.

## What happens at the same moment

- The first moment is only for what happens at the start. Beats begin one beat later.
- `start` and `beat` run one after the other, by the names of their boxes. What one of them sets counts at once.
- After them, the events for every cell and every block run. They all see everything as it was before, and all their changes happen together, as in the Game of Life. If two events set the same variable of the same cell, the one with the later name counts.
- `set:Fire` with a `cell` sets another cell than the own one. If several cells want something different there, the seed decides.
- Many cells at once cannot set a variable that the whole script shares, because it would be left to chance which one is last. `increase` works: it adds everything up.

The same script on the same level with the same seed gives the same result to the last bit, on one core and on all of them. **Chance** depends on the seed, the moment, the cell or block, the box, and the round of the loop, so a `chance` box gives the same answer to everybody who asks it in the same round.

Any number of scripts can play on a level at once, also the same one twice with other settings. They have names, they all see how it was before the beat, and each is its own undo step. See [Several at once](flows.md#several-at-once).

```
script-start fire                          "fire"
script-start fire --settings {"Catch":0.1}  "fire 2"
script-stop --name "fire 2" --undo         takes back only what that one did
script-stop --all                          ends all of them
```

## Limits

They are those of flows, with two more: 10 million steps in one run of an event (rounds of loops and calls), and 1000 functions inside each other. What reaches a limit ends with a message that names the box, and the level is as before. So a loop without end can neither hang Fluint nor crash it.

## Making things

`make-block` makes a block of the level, or a piece of a living thing, depending on what the script is used for. `show-block` shows one for as long as it is asked to on every beat, and takes it away again. `show-cell` does the same for a cell, and fills it.

An event for every cell sees what was before. So what it shows is one beat behind what it sets.

Pieces of living things get their names from the boxes that call the function they are made in, and from the round of the loop: `Branch/Branch 2/Branch 1`. The first piece that a function makes has the name of the call. The others add the name of their own box. So a piece that was changed by hand is found again, and what grows on it goes along. `called` adds a step to the name; it is needed when one function makes several.

## Writing a box in C#

An ordinary static method. Its parameters are the inputs, its result the outputs.

```csharp
public sealed class MyBoxes : IScriptBoxes
{
    [ScriptBox("half-way", "The place in the middle between two others.")]
    public static Pose HalfWay(Pose from, Pose to)
    {
        return from with { Position = (from.Position + to.Position) * 0.5f };
    }

    [ScriptBox("paint", "Gives a block another material.", Acts = true)]
    public static void Paint(IScript script, ScriptBlock block, [Value("Its new material.")] string material = "wood")
    {
        script.Change.SetMaterial(block, material);
    }
}
```

- `Acts` gives it a white wire. Without it, the box only calculates, may be asked any number of times, and must always give the same answer.
- `[Value]` says what an input is for, and its limits ([what it can say](materials.md#describing-values)). A typed value outside of them is a mistake; one that comes over a wire is brought back into them.
- Several outputs are a tuple with names: `(Pose Top, double Length)`.
- Some parameters are no inputs, and the box gets them by itself: `IScript` for the level, the grid and the time, `ScriptDice` for chance, and `PieceName` for what a thing made here is called.
- A `ScriptCell` or `ScriptBlock` without a value is the one that the event runs for. An event that runs for none needs a wire there, unless the parameter has a default (`ScriptBlock except = default`): then it is none.
- `ScriptCells<bool>` is a variable of all cells, and the input is its name.
- A box for any type is a generic method: `static int Count<T>(ScriptList<T> list)`.
- An event is a static method with `[ScriptEvent]` that says when it is next.

Boxes keep nothing in static fields, for the same reasons as [boxes of flows](flows.md#writing-a-box-in-c).

## From the file to the computer

```
.script ──IScriptFormat──▶ ScriptDocument ──IScriptChecker──▶ CheckedScript ─┬─▶ .NET code
           (text)            (as written)     (types, names)     (the contract)    └─▶ a shader (IScriptShaders)
```

**`CheckedScript` is the contract for everybody who turns a script into something that runs.** Every name in it is found, every input has a type and either a value or a wire, every conversion is written down, and there is no mistake left in it. Of each box it says:

| | |
|---|---|
| `Kind` | an operation of the language, a method in C#, a call of a function, a variable, or an event |
| `OnlyCalculates` | whether it has no white wire and changes nothing |
| `NeedsDotNet` | whether it, or anything in the function that it calls, is made in C#. Only .NET can run that |

Maths, comparing, choosing, mixing, colours and noise are **operations** (`ScriptOperations`): the language knows them, and each compiler makes its own code for them. They are not methods in C#. So a script that only uses those can also be turned into a shader. That is how [materials can be scripts](materials.md#a-script-as-a-material): such a script only calculates, and its end is what a surface looks like (`CheckedScript.Surface`).

`Fluint.Scripts.Shaders` writes the shader. It is a module of its own, so another one can take its place. `IScriptSurfaces` calculates the same surface in .NET, for pictures and exports without a graphics card. Both give the same numbers, noise included: `tests/Fluint.Editor.Map.Speed -- Metal --surfaces` compares them on a real card, for every operation and all samples.

The compiler for .NET is in `Fluint.Scripts.Engine`. It makes one piece of machine code for each event, with the loop over all cells in it, so nothing is interpreted. [How fast it is](#speed).

## On objects and in prefabs

Not built yet. This is what the first stage was made for:

- A component holds a list of scripts, each with its own values for settings. `FlowStart.Settings` is the same map.
- One checked and compiled script serves all objects that have it. What differs is only the state: the variables, one set for each object or copy of a prefab.
- A block in a script is a number that the run gives out (`ScriptBlock`), and not an entity. A thing inside of a copy is no entity, but it can have such a number: the copy together with what is in it. So a script can move the leaf of one door, and only there.
- Moving goes through `IScriptChanges`, and a script does not know where that ends up. Today it is an edit when the run is over. For machines and prefabs it will be the place where things are while they play.

## Speed

Millions of cells in a second, on a Mac with 10 cores that was busy with other work, so they are only rough. "All cores" are 4, because tests get no more. `FLUINT_FLOW_SPEED=1 fluint-queue --alone dotnet test tests/Fluint.Scripts.Tests -c Release --filter SpeedTests` measures again.

| | simple loop in C# | careful loop in C# | script, 1 core | script, 4 cores | flow, 1 core | flow, 4 cores |
|---|---|---|---|---|---|---|
| Game of Life, 512² cells | 30 | 590 | 194 | 279 | 61 | 103 |
| Game of Life, 1024² cells | 33 | 972 | 192 | 368 | 74 | 183 |
| Game of Life, 4096² cells | 36 | 562 | 124 | 329 | 69 | 216 |
| Fire, 128 × 32 × 128 cells | 23 | | 73 | 142 | 5.5 | 6.9 |

The simple loop is what one writes first, and it looks at every neighbour of every cell. A script is faster than that because counting neighbours is made with care in C# (`ScriptCells`). Whoever writes the whole rule with the same care is 3 to 5 times faster than a script on one core.

## Parts

| Contract in `Fluint.Layer.Scripts` | Does |
|---|---|
| `IScriptBoxes` | boxes and events in C# |
| `IScriptFormat` | reads and writes `.script` files |
| `IScriptChecker` | finds mistakes, and makes a `CheckedScript` |
| `IScriptRunner` | checks, starts and changes scripts |
| `IScriptEditor` | changes scripts step by step, with undo; see [The script panel](script-panel.md) |
| `IScriptShaders` | turns a surface into code for graphics cards |
| `IScriptSurfaces` | calculates a surface in .NET |
| `IScriptGrowth` | prepares scripts that grow living things |
| `IFlowPlayer`, in `Fluint.Layer.Flows` | plays flows and scripts on a level: time, pause, showing, the undo step |

## Easy to change

What people will see most is in few places on purpose: the words of the file in `ScriptFormat`, names and colours of types in `ScriptTypes`, names and descriptions of the operations in `ScriptOperations`, and those of the other boxes at their methods.
