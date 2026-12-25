# Machines

A mechanism in a level can run: a crank turns, a piston goes up and down, gears turn each other in the exact ratio of their teeth. You join parts with **joints**, put a **motor** on one of them and press Play. Stop puts everything back. Running never changes the level.

![An engine that lifts a weight, at rest](images/machine-rest.png)

![The same engine after 3.4 seconds](images/machine-running.png)

This is exact motion, without masses and forces: parts of machines do not push each other when they touch. They do push [loose things](loose-things.md), which fall and collide in the same run.

## With the mouse

The tool **Joint** (`J`) connects two parts:

1. Choose in Details which joint it will be, and the speed of a motor if you want one.
2. Click a round edge or a hole of the part that **moves**. The part swings a little, so that you see what you chose. Scroll for a larger or smaller group.
3. Click what it moves **on**, or empty space for the level.

Without anything round, a straight edge or the face under the mouse gives the axis.

| | |
|---|---|
| Play, Pause, Stop | at the top of the 3D view as soon as the level has a joint, and in the panel "Machine". In [Render](view-looks.md#the-finished-picture) they come when the mouse is near |
| Move a machine by hand | drag a part with the tool Joint. Everything that is joined goes along |
| Select a joint | click its mark with the Select tool, easiest in the look [Blueprint](view-looks.md), or its name in "Objects" or "Machine" |
| Change it | in Details: motor, limits, teeth, wheels. "Move to" turns the machine to an angle |
| Remove it | `Delete` |

With the Select tool a drag changes the level, as always.

## Joints

| Kind | |
|---|---|
| Hinge | the part turns about the axis. Can have a motor (turns per minute) and limits (degrees) |
| Slider | the part moves along the axis and does not turn. Motor in metres per second, limits in metres |
| Fixed | the part is held by the other one |
| Gears | two gears turn in the ratio of their teeth. The other one can be a ring with its teeth inside |
| Cable | a tight cable from one wheel to another, or tied to a part |

- A **part** is an object or a group. It moves when a hinge, a slider or a fixed joint says so. Everything else stands still, unless it is [loose](loose-things.md).
- Gears and cables only say how two parts depend on each other. Each part still needs its hinge or slider.
- Angles and places count from where the part is at rest. An angle goes on after a whole turn: 720 is two turns. Turning is positive counter-clockwise when the axis points at you.
- The teeth do not push. The ratio is exact, and the teeth are only for the eye. `machine-check` says when they run into each other.
- A cable does not get longer and never hangs loose. The editor draws a thin line for it, but pictures and exports only have the blocks of the level.

A joint is an object with a name. It belongs to its part, so it is moved, turned, copied and deleted with it. A copy of a machine is a machine of its own. When something is deleted that a joint holds on to, the joint goes too, and the answer says so. The same happens to the joints of a group that is taken apart. In a [shared level](multiplayer.md) one person can delete what another one joins at the same moment: then the joint stays and says what is missing.

Copies of [prefabs](prefabs.md) can be parts. Joints *inside* a prefab do not run in its copies.

## While it runs

- Time goes in steps of 1/120 s, however fast pictures are drawn. **The same run always gives the same result.** On a slow computer the machine gets slower, not less exact.
- What moves is not part of the level: it is not saved, not undone and does not mark the level as changed. Saving while it runs saves the machine at rest.
- When you change the speed of a motor, or something that stands still, the machine goes on with it. Any other change to a joint or a moving part stops the machine and puts it back, and your change stays.
- At a limit, or when parts block each other, it pauses and says why.
- In a shared level everyone runs the machines for themselves.

## For agents

Joints are made with `level-edit`. No window is needed.

```json
[
    {"op": "create_joint", "kind": "hinge", "name": "crank", "part": "crankshaft", "on": "frame", "speed": 60},
    {"op": "create_joint", "kind": "gears", "part": "pinion", "on": "big-gear"},
    {"op": "set_joint", "joint": "crank", "least": -90, "most": 90},
    {"op": "set_motor", "joint": "crank", "speed": 30}
]
```

A hinge without `at` and `axis` goes where both parts have something round on one axis. Teeth are counted when they are left out. `delete` removes a joint, and `arrange` renames it.

| Command | Access | |
|---|---|---|
| `machine-status` | Read | all joints with angle, place, speed and motor, how many things are loose, and what is wrong |
| `machine-check` | Write | the same, and runs the machine for a while to find parts that run into each other. Puts everything back |
| `machine-axes <object>` | Read | the round edges and holes of an object |
| `machine-play`, `machine-pause`, `machine-stop` | Write | in time with the clock |
| `machine-run --to 10` | Write | to an exact time, as fast as the computer can. Or `--for 2.5` from now |
| `machine-read <joint>` | Read | the exact angle or place, and the speed. With `--object crate` where an object is now |
| `machine-keep` | Write | writes where the [loose things](loose-things.md) lie into the level |
| `machine-drive <joint> <value>` | Write | turns the joint to an angle or moves it to a place, and everything else along |
| `machine-speed <joint> <speed>` | Write | another speed until Stop, without changing the level |

`level-picture` shows the parts where they are now. `level-check` has the problems of joints too: gears that are too far apart for their teeth, joints with a missing part, and joints that hold each other so that nothing can turn.

`samples/machines/engine.json` is the engine above as operations for `level-edit`.

## For code

`ILevelRunner` lets a level run, with or without a window, and `IMachines` is about its joints:

```csharp
runner.RunTo(level, 10);                            // Ten seconds, as fast as the computer can.
var angle = machines.Read(level, crank).Value;      // In degrees.
machines.SetSpeed(level, crank, 30);                // Until Stop; the level still says 60.
machines.Drive(level, crank, 90);                   // By hand.
runner.Stop(level);                                 // Everything is back in its place.
```

| | |
|---|---|
| `Joint`, `Motor`, `JointLimits`, `GearPair`, `Cable` | the components in the level |
| `ILevelRunner` | the clock: Play, Pause, Stop, for machines, [loose things](loose-things.md) and [scripts on objects](scripts.md#on-objects-and-in-prefabs) |
| `IMachines` | moves, reads and checks |
| `LevelMotion`, in `LevelDocument.Motion` | where the parts are now. Whoever shows a level asks it: `PoseOf(entity, atRest)` |
| `IRoundEdges` | finds round edges, holes and teeth in a block |

`LevelMotion` is plain data in `Fluint.Layer`, so a machine goes on when the module that runs it is [replaced](module-hot-swap.md).

The views draw a part that moves like a [copy](drawing.md): its shape goes to the graphics card once, and then only its place.

Two contracts of the map editor are new and not only for machines: `IMapOverlay` shows something in the views whatever tool is active, and `IObjectDetails` adds a section to Details for components of a module.

## How it is calculated

Every part hangs on another one by one joint, back to the level. So one number per joint, an angle or a distance, says where everything is. The joints that are left over close loops, such as crank, rod and piston. They, the gears and the cables are equations between those numbers.

At each step the motors give their numbers from the time that has gone by, not from the step before. The others are solved so that all equations are true. Gears are plain sums and need no solving. Nothing is added up from small movements, so **no error can grow**, however long it runs. All of this is in double precision.

When there are more joints than are needed, such as two rails for one drawer, the superfluous ones are left out as long as they agree. When they do not, the message names them.

### Why not a physics library

Libraries for games, such as [BepuPhysics](https://github.com/bepu/bepuphysics2), were made for thousands of things that fall and collide:

| | Joints solved exactly (this) | A library such as BepuPhysics |
|---|---|---|
| Where things are | follows from the joints | is added up from speeds in small steps, and joints pull parts back when they drift |
| Closed loops, planetary gears | exact, after ten hours too | a little soft. How much depends on masses, step and number of tries |
| Precision | double | single |
| Gear ratios | exact | as a constraint between speeds, so angles can creep |
| Two motors against each other | can be named | something gives way |
| Falling, stacking, colliding | not at all | what it is made for |
| Size | a few thousand lines of our own | a dependency |

So a library is the wrong tool for machines and the right one for [loose things](loose-things.md) that fall. The two work side by side: joined parts push loose ones as bodies whose movement is given.

Forces fit in here without another engine. The equations of motion need the same numbers per joint and the same derivatives of the same equations, together with the mass of each part.
