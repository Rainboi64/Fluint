# Scripts

A script is a program that is drawn: boxes joined by wires. It can make and move objects, fill the space of a level with cells that influence each other, or grow a living thing. All of these are the same language. Only the box where they begin is different.

**White wires are order, coloured wires are values.** A box with a white wire does something, and then the next one does. A box without one only calculates, whenever somebody needs its result.

A person draws scripts in the [script panel](script-panel.md), and puts them [on objects](#on-objects-and-in-prefabs) in Details. Files of the older language, `.flow`, can be [turned into scripts](old-flows.md).

```
script-boxes                    what a script can be built of
file-write scripts/life.script ...
script-check life               what is wrong with it
script-start life               play it on the open level
script-status                   how it is doing, and what its variables are now
script-step, script-pause, script-play, script-change, script-restart, script-stop
level-edit {"op": "grow", "script": "tree", "position": [4,0,2]}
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
| `grid` | for cells: `size` (to the east, up, to the south), `at` (the lowest corner), `cell` (metres), `edge` (`empty`, or `wrap`: what leaves on one side comes in on the other). With a `name` it belongs to the level, see [Shared values](shared-values.md) |

| Variable | |
|---|---|
| `variable`, `type` | the name, and one of the [types](#types) |
| `per` | nothing for one value for the whole script; `cell` for one in every cell; `run` for one that every run of an event or a function has for itself |
| `of` | `level` when it belongs to the level, and all scripts that name it mean the same one: [Shared values](shared-values.md) |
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
| `when`, `after`, `told`, `touched`, `held`, `key`, `taken-over`, `given-back`, `every-step` | see [What happens to it](#what-happens-to-it) |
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

## What a run does to the level

`script-start` runs a script **into** the level. It works on a copy that is made at the start, on threads of its own, so the window stays smooth. What it does is shown in the level about twelve times a second. These intermediate states are in nobody's undo list. When it ends they are taken back, and the result is made in the same moment as **one undo step** of whoever started it. New blocks are in a group with the name of the script.

- A script does not see what people build while it plays.
- What somebody else changes meanwhile stays as they leave it, and a note in the status names it. In a shared level this includes what somebody holds.
- A script can do no more than whoever started it. Boxes get no commands, files, network or modules from Fluint. A box in C# comes in through the approval for modules only, and like every module it is a program and not in a cage.
- Saving while a script plays saves what is shown.

A change in the [script panel](script-panel.md) or with `script-edit` counts from the next moment on, never in the middle of one. The cells, the objects, the time and the variables stay. After the file was changed in another way, `script-change` reads it again. With a mistake in it, the run goes on with the last rules that worked, and the status says what is wrong. The size, the place and the edge of the grid cannot change this way, because the cells would lose their places. `script-restart` puts the level back to how it was before the run and starts again.

### Several at once

Any number of scripts can play on a level at once, also the same one twice with other settings. Each has a name: that of its file, and a number for the next one, or what `--name` says.

```
script-start fire                          "fire"
script-start fire --settings {"Catch":0.1}  "fire 2"
script-pause --name "fire 2"               only that one
script-stop --name "fire 2" --undo         takes back only what that one did
script-play --all, script-stop --all       all of them, in one go
```

Without a name a command means the only one that plays. If there are several, it says which ones, and does nothing.

- **They live in the same world.** What one makes, the others can see and change. All that do something at the same moment first calculate, from how everything was before, and then what they want is carried out in the order in which they were started. So if two of them paint the same block, the later one counts, every time. One that is started again keeps its place.
- **They share the clock.** When the computer is too slow, all of them get slower alike. Those with speed 0, which are as fast as possible, have a clock of their own.
- **Each is its own undo step.** `script-stop --undo` takes away only what that one did. If another one has changed the same block, that change stays. What was made by a script that is taken back goes away with it, also if another one has painted it.
- **A mistake in one** ends only that one. A box that hangs holds up all of them until the limit for a moment is reached, and then the others go on.

## Limits

A person changes them in the settings of `Scripts` (the file `RunLimits.json`). A script that reaches one ends with a message that names the box, and the level is as before, or keeps what was made with `script-start --keep_on_error`. So a loop without end can neither hang Fluint nor crash it.

| | |
|---|---|
| steps in one run of an event: rounds of loops, and calls | 10 million |
| functions inside each other | 1000 |
| cells that are set at once from elsewhere | 20 million |
| things that change at once | 2 million |
| objects that a run has made | 10 000 |
| pieces that scripts have made loose, also those that lie still | 3000 |
| cells, all variables together | 64 million |
| time for one moment | 10 seconds |
| boxes | 5000 in all |

`script-stop` works in the middle of a moment. .NET cannot end a thread from outside, so a C# box that hangs and never looks up is left behind: the run ends and the level is fine, but that box uses a core until Fluint is closed. A note says so. Living things have [limits of their own](living-things.md#when-something-is-wrong).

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
- A `ScriptBlock` without a wire is the one that the event runs for, and otherwise the object that the script is on. A `ScriptCell` is the one that the event runs for. With `[NoneWithoutWire]` it is none instead, as in `tell`, which then speaks to all scripts.
- `ScriptCells<bool>` is a variable of all cells, and the input is its name.
- A box for any type is a generic method: `static int Count<T>(ScriptList<T> list)`.
- An event is a static method with `[ScriptEvent]` that says when it is next.

The rules:

1. **Change things only through `script.Change`.** It happens when everybody in the moment is done.
2. **Keep nothing in static fields.** One method serves every script and every core. What has to be remembered belongs in a variable.
3. **Chance is `ScriptDice`**, time is `script.Time`. `Random`, `DateTime` and `Guid.NewGuid` give something else every time.

**When a module with boxes is replaced while a script runs**, the run waits between two moments and goes on with the new one. If something it needs is gone, it stays paused and says so. When what plays the scripts is itself replaced, runs end and keep what they have made.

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

An object, a group or a [surface](shared-values.md#a-surface) can have scripts. They run while the level plays, together with [machines](machines.md) and [loose things](loose-things.md): the same Play, Pause and Stop. **Nothing they do is in the level** until somebody [keeps it](shared-values.md#play-stop-and-keeping-it). Stop puts everything back.

```json
[
    {"op": "add_script", "objects": ["leaf"], "script": "door", "settings": {"Speed": 2}},
    {"op": "set_script", "objects": ["leaf"], "script": "door", "set": {"Near": 3}, "unset": ["Speed"]},
    {"op": "remove_script", "objects": ["leaf"], "script": "door"}
]
```

In Details, "Scripts" lists them with their settings, and a click on the name of one shows it in the [script panel](script-panel.md). The list is part of the level: it is saved, copied, undone and shared. When an object has the same script twice, `number` says which one is meant, counted from 1.

**A script knows its object.** `own-block` is the object or group that it is on. Move that, and a group moves with all that is in it. On a [repeat](repeat.md) it moves all of it; on the first of a repeat only that one.

### A prefab with a script is an actor

Put `door.script` on the leaf of a door and make a [prefab](prefabs.md) of it. Every copy opens by itself: each has variables of its own, and the settings can differ from copy to copy.

```json
[
    {"op": "place_copy", "prefab": "door", "name": "back-door", "position": [6, 0, 0]},
    {"op": "set_copy_settings", "objects": ["back-door"], "set": {"Speed": 0.4, "leaf/Near": 3}}
]
```

`Speed` counts for every script in the copy that has such a setting, `leaf/Near` only for the object `leaf`. The copy goes before the prefab, and the prefab before the script.

A script in a copy sees and moves the parts of its own copy, and everything outside of copies. **What is in another copy it cannot reach.** It sees that copy as one object, and can tell it something:

```
tell  message: "open"  to: the copy         everything in it hears that
told  message: "open"                       in the script that listens
```

### What happens to it

| Event | |
|---|---|
| `start` | when the level begins to play, and in a copy that is made while it plays, right after that |
| `beat` | again and again |
| `when` | something becomes true that was not: somebody comes near (`is-something-at` with a `class`), a joint has turned far enough (`joint.at`), a variable is large enough |
| `told` | a script says something with `tell`, or somebody does with `script-tell` |
| `touched` | something hits the object: which one, where, and how hard, in m/s. One of the two has to be [loose](#letting-things-fall). Both hear it, once for each hit; lying on something is none |
| `held` | the script is held as a [brush](brush.md#a-script-as-a-brush) |
| `every-step` | in every step of the level's clock, 120 times in a second |
| `key`, `taken-over`, `given-back` | see [Keys](#keys) |
| `after` | the end of a moment in which the script did something. It sees what is new |

Events come from modules, as boxes do. `ScriptWhen` in `Fluint.Layer.Scripts` says which kinds there are, and a module sends news of its own kind with `ILevelScripts.Tell`.

### Getting and setting what something has

Drag an object, a joint or a group from the list of objects into the drawing, or choose it with "+ Item" at the right. It becomes a box of its own: the script points at it. Pull a wire from it into the empty, and the list offers to get or set each [property](properties.md) that this thing has: the speed of a motor, the brightness of a light, its material, its size, its place.

```json
{"name":"hinge","box":"points-at","set":{"id":"6c1e03a5f7b29d48-4","name":"hinge"}}
{"name":"open","box":"get-property:joint.at","from":{"item":"hinge"}}
{"name":"shine","box":"set-property:light.intensity","from":{"item":"lamp","to":"open"}}
```

- **It is kept by its id**, so another name for it breaks nothing. The name is only for reading, and counts where nothing has the id.
- **In a copy of a prefab it is the thing of that copy.** Every copy of a door has a lamp of its own.
- **The same in a copy of a machine or a group.** What was copied together belongs together: the script on a copied cart means the wheels of the copy. That also counts for a script that comes onto the copy later.
- **A script for many machines** has settings of the type `block` instead. In the Details of an object, drag a joint or a lamp onto such a setting. For agents the setting is the name: `"settings": {"Steering": "front-hinge"}`. It is kept by its id as well.
- **When it is gone**, the script says so and goes on. Reading gives `otherwise`, and setting does nothing. "Point at something else" in the Details repairs it, and the wires stay.
- Without a wire at `item`, both mean the object that the script is on. Any box that gives an object can lead there: what was touched, what was just made, what `find-block` found.
- It can be said again and again. When nothing changes, nothing happens. When two scripts set the same, the later one counts.

Scripts from before are read as what they mean now, and saved that way with the next change.

### Keys

What a key does is said in a script. It hears keys as long as somebody has [taken over](machines.md#driving-with-keys) its object, the machine that this belongs to, or something in its group.

| Box | |
|---|---|
| `key` | an event with two white outputs: the key `goes_down`, or it `goes_up`. It happens in the very step in which the key does |
| `key-axis` | two keys as one number: 1, -1, or 0 with none or both. `times` makes a speed or an angle of it |
| `is-key-held` | whether a key is held now |
| `taken-over`, `given-back` | events: somebody has clicked it, or has pressed Esc. Keys that are still held go up before `given-back` |
| `take-over`, `give-back` | the script does it itself: at the start of the level, or when somebody gets into a car. Esc still gives it back |
| `follow-with-camera` | how far behind and above the camera goes along, and how softly. It counts until something else is taken over. Without it the camera chooses by itself |

To drive, use `every-step`, a `key-axis` for each pair of keys, and set `motor.speed` or `motor_place.to` of a joint. For something that happens once, such as a brake or a jump, use `key`. The name of the key can be a setting: `get:Key` into the input `key`. The line at the top of the view shows the keys of the script, and it finds them by reading the script. A key that is only put together while the script runs works, but it is not in that line.

In the list of boxes all of these are found by "key", "press", "input" or the name of a key, such as "W". Esc, and everything with Cmd or Ctrl, always belong to the editor.

### Doing something later

There is no box "wait" in the middle of a white wire, because everything after it would have to remember what was before it. Instead a script tells itself something: `tell` with `itself` and `after: 2`, and `told` goes on from there. The state is in the variables, where it can be seen.

### Placing things

`place-prefab` puts a copy into the level that plays, and `make-block` makes a block. Boxes after them already have the new thing: they can move it, keep it in a variable of the type `block`, or tell it something. The scripts in it begin in the next moment. Stop takes it away again, and "Keep it like this" makes it [a part of the level](shared-values.md#play-stop-and-keeping-it).

A copy is moved by its origin, a block by its middle.

`ground-below` is the place straight below or above on a [surface](shared-values.md#a-surface), so that a thing can stand on it. `cell-at` in a grid of the level that is one cell high finds the cell of a place at any height; in a grid of its own a script finds only what is in it. `cell-beside-with` is the neighbour that has the most or the least of something: with `Height`, the way downhill.

### Letting things fall

What is [loose](loose-things.md#together-with-scripts) falls and collides. What scripts make and move is solid for it, and scripts can let things fall themselves:

| Box | |
|---|---|
| `set-property:loose` | lets a thing fall from now on. Off, it takes hold of it again |
| `set-property:loose.apart` | the same, and each piece of a group or a copy falls for itself |
| `push` | makes it faster in the direction in which a place looks. `strength` is how much faster, in m/s, whatever it weighs. `tumble` turns it |
| `get-property:going.speed` | how fast it is. `going.along` says where to, `going.turning` how fast it turns, and `going.rests` whether it lies still |

A copy whose prefab has the mark is loose as soon as `place-prefab` has made it.

**A script moves something, or it is loose, never both.** `move-block` on something loose is an error. Take hold of it first; both can happen in the same moment. `push` on something that is not loose does nothing.

A house that falls apart when it is hit hard:

```json
{"name":"hit","box":"touched","set":{"hard":7},"then":"apart"}
{"name":"apart","box":"set-property:loose.apart","set":{"to":true},"then":"up"}
{"name":"up","box":"push","from":{"along":"steep"},"set":{"strength":4,"tumble":0.5}}
{"name":"steep","box":"turn","from":{"from":"itself"},"set":{"tilt":-70}}
{"name":"itself","box":"own-block"}
```

### Order

Time goes in the steps of the level, 1/120 s. In each, first the scripts run, then the machines, then the loose things. A motor with a [strongest force](machines.md#weight-and-forces) does not become stronger when a script sets its speed.

A level without scripts pays nothing for them, and one whose scripts only wait nearly nothing. In a step in which a script has something to do, everything that machines and loose things have moved is looked up first: about 2.5 ms for a thousand moving things, however many scripts there are.

- All scripts calculate from how everything was before. So none is ahead of another, and they can do it on many cores.
- Then what they want is carried out in one order: that of the objects in the level, in a copy that of the prefab, on one object that of its list. When two move the same thing, the later one counts.
- What is said is heard in the next step.

The same run gives the same result on any number of cores.

An error stops the time and says which script, on which object, in which box. A script that is changed while the level plays counts at once and keeps its variables. One that is broken goes on as it was before, until it is whole again. A new setting or a new script lets that object begin anew.

### Four levels to try

They are in `samples/scripts`, as operations for `level-edit`. Copy the `.script` files into the folder `scripts` first.

| | |
|---|---|
| `doors.json` | three copies of a door with different speeds, and people who walk through |
| `lamps.json` | two levers, and lamps that listen to one of them |
| `drums.json` | drums that a script lets fall, a paddle that pushes them down three ramps, and bells that ring when they are hit. It uses `drop`, `bell` and `walk` |
| `meadow.json` | the prefab of a flower, for the brush `plant` |

### Commands

| Command | |
|---|---|
| `script-objects` | all scripts on objects and in copies, with their settings, their variables and what is wrong |
| `script-values` | all [shared values](shared-values.md#who-does-what), and which script reads or changes them |
| `script-tell --message open --to back-door` | says something to one object, or to all scripts |
| `machine-play`, `machine-run`, `machine-pause`, `machine-stop` | the clock |

`script-start` is something else: it runs a script [**into** the level](#what-a-run-does-to-the-level), as one undo step.

### For code

```csharp
runner.RunTo(level, 2);                                                       // Machines, loose things and scripts.
scripts.Tell(level, new ScriptSignal(ScriptSignal.Told) { Text = "open" });   // To all of them.
var actors = scripts.Inspect(level).Actors;                                   // Variables, settings, problems.
var place = level.Motion.PoseOf(leaf, level.PoseOf(leaf));                    // Where something is now.
var things = level.Motion.Things;                                             // What is only there while it plays.
```

`ObjectScripts` is the list on an object, and `CopySettings` what a copy sets differently. `ILevelScripts` runs them. Like machines and loose things, it is an `IMover` that the one clock, `ILevelRunner`, asks in every step.

One checked and compiled script serves all objects that have it. Only the variables are there once for each.

### What it does not do yet

- When a prefab is changed while the level plays, the level stops.
- It cannot change a setting of the [material](materials.md#a-script-as-a-material) on its own object alone. It can give it another material, as `lamp.script` does.

## Speed

Millions of cells in a second, on a Mac with 10 cores that was busy with other work, so they are only rough. Tests get no more than 4 cores. `FLUINT_SPEED=1 fluint-queue --alone dotnet test tests/Fluint.Scripts.Tests -c Release --filter SpeedTests` measures again.

| | simple loop in C# | careful loop in C# | script, 1 core | script, 4 cores |
|---|---|---|---|---|
| Game of Life, 512² cells | 30 | 590 | 194 | 279 |
| Game of Life, 1024² cells | 33 | 972 | 192 | 368 |
| Game of Life, 4096² cells | 36 | 562 | 124 | 329 |
| Fire, 128 × 32 × 128 cells | 23 | | 73 | 142 |

The simple loop is what one writes first, and it looks at every neighbour of every cell. A script is faster than that because counting neighbours is made with care in C# (`ScriptCells`). Whoever writes the whole rule with the same care is 3 to 5 times faster than a script on one core.

Scripts on objects, in milliseconds. A step is 1/120 of a second. `fluint-queue --alone dotnet run -c Release --project tests/Fluint.Editor.Map.Speed -- Metal --scripts` measures again.

| | Play | one step, usually | one step, 95 of 100 | one picture |
|---|---|---|---|---|
| 1,000 objects, and the script of each moves it in every step | 139 | 4.3 | 5.2 | 0.3 |
| 100 copies of the door prefab, and people who walk through | 96 | 0.02 | 1.5 | 0.01 |

At 60 pictures a second the first one needs 8.5 ms for every picture, a little more than the 8 ms that a level gets, so it plays slightly slower than real time. With a beat of 0.1 seconds the same objects have work in only one of 12 steps.

## Parts

| Contract in `Fluint.Layer.Scripts` | Does |
|---|---|
| `IScriptBoxes` | boxes and events in C# |
| `IScriptFormat` | reads and writes `.script` files |
| `IScriptChecker` | finds mistakes, and makes a `CheckedScript` |
| `IScriptRunner` | checks, starts and changes scripts |
| `ILevelScripts` | runs the scripts on objects while the level plays |
| `IScriptEditor` | changes scripts step by step, with undo; see [The script panel](script-panel.md) |
| `IScriptShaders` | turns a surface into code for graphics cards |
| `IScriptSurfaces` | calculates a surface in .NET |
| `IScriptGrowth` | prepares scripts that grow living things |
| `IRunPlayer`, in `Fluint.Layer.Playing` | plays scripts on a level: time, pause, showing, the undo step |
| `IGrowthCalculator`, there too | works out a living thing |
| `ICellGridFactory`, `ICoreScheduler`, `IPlayStages`, there too | the cells, sharing work between cores, and the objects of a level that plays |

## Easy to change

What people will see most is in few places on purpose: the words of the file in `ScriptFormat`, names and colours of types in `ScriptTypes`, names and descriptions of the operations in `ScriptOperations`, and those of the other boxes at their methods.
