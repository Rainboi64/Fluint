# Loose things

What is marked as **loose** falls when the level runs. It collides, stacks, topples and slides, and [machines](machines.md) and [scripts](#together-with-scripts) push it. Everything else stands still and is what it falls on. When the level has [air](air.md), it is slowed, carried and blown away by it as its shape says. Stop puts everything back. Running never changes the level.

![A wall of bricks, a weight that a motor swings and dominoes on a table, at rest](images/loose-rest.png)

![The same level after 2.5 seconds](images/loose-running.png)

## With the mouse

| | |
|---|---|
| Mark something | select it and tick "Loose" in Details |
| A group | is one piece. Tick "Falls apart" too, and each object in it falls for itself, like the bricks of a wall |
| A [repeat](repeat.md) | each of its copies falls for itself |
| Play, Pause, Stop | the same ones as for machines, at the top of the 3D view and in the panel "Machine" |
| Throw something | while the level plays, drag it. Let go while the mouse moves, and it flies on [as fast as the mouse](machines.md#a-hand-on-a-running-machine). Off its middle it spins too. This also works in Render, and with what scripts have made |
| Keep it like this | the button next to Stop. Everything loose stays where it lies now, as one undo step. So does [what scripts have done](shared-values.md#play-stop-and-keeping-it) |

"Keep it like this" is also a way to build: let a heap of stones fall once, and keep it. What joints move goes back, except where the whole machine is [free](machines.md#free-machines): then all of it stays there, with its joints at rest.

The nearest mark counts. A loose cup in a loose cupboard is a thing of its own. What a joint moves stays in its joint, even if it is marked. Then its whole machine feels its [weight](machines.md#weight-and-forces). When something loose carries joints and no joint moves it, it is a [free machine](machines.md#free-machines) with all that is joined to it, and they fall and roll together.

The mark is part of the level: it is saved, copied, undone and shared, and a [prefab](prefabs.md) can have it. A group that falls as one piece stays one piece in its prefab. When a loose group is taken apart, its objects take the mark over.

## How heavy, how smooth, how bouncy

These are values of the [material](materials.md), in its part `matter`:

| Value | Limits | When nothing is said | |
|---|---|---|---|
| `density` | 1 to 30000 kg/m³ | 1000, like water | a thing weighs its volume times this |
| `friction` | 0 to 2 | 0.6 | a block begins to slide on a slope that rises more than this for each metre. Between two materials it is the root of their product |
| `bounciness` | 0 to 1 | 0 | how much of its speed is left after a hit. The bouncier of the two counts |
| `rolling` | 0 to 1 | 0.01 | what rolls is held back by this part of its weight: 0.002 is steel on steel, 0.01 a tyre on a road, 0.2 loose sand. The larger one of two materials counts. Only round parts of [free machines](machines.md) feel it, loose things do not |

`material-set wood matter.density=650` sets one. The files in `samples/materials` have them. As with metal, a name alone says nothing: `steel` without a file is as heavy as everything else.

A block with several materials has the values of the one that covers most of it. In a group each block has its own weight, and the heaviest one says how the whole slides and bounces.

## While it runs

- Time goes in steps of 1/120 s, the same as for machines. **The same run gives the same result**, to the last bit, on the same computer. On a slow computer everything gets slower, not less exact.
- What lies still costs nothing until something touches it.
- When you change something that stands still, the run goes on with it. When you change a loose thing or a mark, the run stops, everything goes back, and your change stays.
- What overlaps at the start does not fly apart. Such things ignore each other until they are free of each other.
- A block that is hollow, bent or full of holes is divided into simple pieces, so a ball rolls through an arch. Slivers thinner than a fifth of a millimetre are left out. When that is not possible, a simpler shape is used, and `machine-status` says so.
- A block with an open side has no volume and stays where it is. `level-check` names it (rule `loose`), and a [note](machines.md#when-something-is-wrong) at the block offers to let it stand.
- Hidden things and triggers are not there for loose things.
- On a [surface](shared-values.md#a-surface) things lie, roll and slide as on a block. When scripts or a person change its form while the level plays, what lies there moves with it. Below it there is nothing, and nothing falls through from above.
- What falls out of the level stops 1000 m below it.
- In a [shared level](multiplayer.md) everyone runs it for themselves.

## Together with scripts

What [scripts](scripts.md#letting-things-fall) make and move is there for loose things like everything else. A door that a script opens pushes the crate behind it, and a stone lands on a block that a script has just made.

**A script moves something, or it is loose. Never both at once.**

| | Who says where it is | How a script acts on it |
|---|---|---|
| not loose | the script | `move-block`. It pushes what is loose, and nothing pushes it back |
| loose | gravity and what it hits | `push`, or `set-property:loose` with false, which takes hold of it |

`move-block` on something loose stops the time with a message that says so. When a script would move its own object and that is marked loose, `script-objects` and `level-check` say it before anybody plays.

- **A copy that a script makes** is loose from the first moment when its prefab has the mark. Copies that are in the level go by the mark they have there.
- **Falls apart** works for copies too: each piece of it falls for itself from then on, with its own weight.
- **What a script moves goes evenly** from one of its places to the next, also when it is moved only ten times a second. So it pushes, and does not hit like a hammer. For loose things it is one beat behind. A jump of more than 2.5 m in one step is a jump: what is in between is not hit.
- **A hit reaches the scripts of both**, once for each hit and not in every step: [`touched`](scripts.md#what-happens-to-it).
- Scripts can have at most 3000 loose pieces at once. The [limit](scripts.md#limits) can be changed.

What a script lets fall in one moment, in milliseconds for a step of 1/120 s, on a Mac with 10 cores. `tests/Fluint.Editor.Map.Speed -- Metal --loose 1000 --made` measures it.

| Blocks | in the air | falling onto each other | lying still |
|---|---|---|---|
| 1000 | 1.0 | 2.7 | 0.05 |
| 3000 | 2.7 | 5.1 | 0.09 |

At 60 pictures a second, 3000 blocks that all fall onto each other play a little slower than real time.

`samples/scripts/drums.json` is a small level for it: a script lets drums fall, a paddle pushes them, they roll down three ramps, and bells ring when they are hit. In [`samples/world`](shared-values.md#an-example-a-small-world) an asteroid breaks houses into their pieces.

## For agents

```json
[
    {"op": "create_box", "name": "crate", "min": [0, 3, 0], "max": [1, 4, 1], "material": "wood"},
    {"op": "set_loose", "objects": ["crate"]},
    {"op": "set_loose", "objects": ["wall"], "apart": true},
    {"op": "set_loose", "objects": ["lamp"], "loose": false}
]
```

| Command | |
|---|---|
| `machine-status` | how many things are loose, how many still move, and what is wrong |
| `machine-run --to 5` | to an exact time, as fast as the computer can |
| `machine-read --object crate` | where it is now, how it is turned and how fast it moves. It finds what scripts have made by its name too |
| `machine-keep` | writes where the loose things lie, and what scripts have done, into the level and ends the run. With names, only those |
| `machine-fling crate --speed 3 5 0` | throws it. `--at` says at which point, and beside the middle it also gets a spin |
| `machine-stop` | everything goes back |

`level-picture` shows the things where they are now. `samples/loose/bricks-and-dominoes.json` is the level above as operations for `level-edit`.

## For code

```csharp
runner.RunTo(level, 2);                                  // Machines and loose things together.
var place = level.Motion.PoseOf(crate, level.PoseOf(crate));
hand.Hold(level, level.Motion.MoverOf(crate)!.Value, corner, corner + up);   // LetGo throws it with the speed of the hand.
runner.Stop(level);
```

| Contract | Implemented in | |
|---|---|---|
| `ILevelRunner` | `Fluint.Machines.Runner` | the one clock with Play, Pause and Stop |
| `IMachines` | `Fluint.Machines.Engine` | moves what has joints |
| `ILooseThings` | `Fluint.Machines.Bodies` | moves what is loose |
| `ILevelHand` | `Fluint.Machines.Runner` | holds and throws whatever moves: loose things, parts on joints, and what scripts let fall |
| `IMatter` | `Fluint.Machines.Runner` | how heavy something is, for loose things and machines alike |
| `Loose`, `MaterialMatter` | `Fluint.Layer` | the mark, and the values of a material |

In each step the runner first asks the [scripts](scripts.md#on-objects-and-in-prefabs), then the machines and then the loose things, so a crank knows nothing about the box that it pushes. Machines that feel their weight are the exception: they move together with the loose things that touch them, four times in each step (`IMachines.StepTogether`). All write into `LevelMotion`, and everyone who draws reads only that.

All three modules can be [replaced](module-hot-swap.md) in the middle of a run. Places and speeds are in `LevelMotion`, and a new version makes its world from them.

## How it is calculated

[BepuPhysics](https://github.com/bepu/bepuphysics2) 2.5.0-beta.33 does the collisions. Only `Fluint.Machines.Bodies` refers to it, and nothing of it can be seen in a contract. [Machines](machines.md#why-not-a-physics-library) keep their exact joints.

It is a beta version, because 2.4.0, the last finished one, has a fault that cannot be avoided from outside. Where a flat side lay on a block, it looked at the first 8 corners only. With 16 corners those are all on one half of a disc, so the other half sank and the disc fell through the floor. The new version looks at all of them. `LooseShapeTests` drops things of many forms and sizes, so it shows whether another version can be used.

It uses one thread, because its result depends on the number of threads. Each step is divided into four, which keeps a stack of ten standing. Bouncing is added after each step, because the library only has springs.

What has stayed within 2 mm and half a degree for a second may fall asleep even while it trembles. A block that rocks between others goes a little further to and fro: within 8 mm and two degrees it may fall asleep after four seconds. What moves or rolls on, however slowly, leaves these places before that and stays awake.

The first seconds with many things are slower, because .NET first translates the library quickly and makes the code fast only where it is used a lot. With 1000 blocks on an Apple M4 a step takes about 5.5 ms while they land, and about 1.4 ms from 1.8 seconds after Play on. A step may take 8.3 ms, so the level still runs in real time. A library that was translated before (ReadyToRun) takes 3.3 ms in this time. It is not used: it would be three and a half times as large and need its own file for each kind of computer. `--loose 1000 --begin` of `tests/Fluint.Editor.Map.Speed` measures it.

How close it is to the formulas, from the tests:

| | Formula | Measured |
|---|---|---|
| Falls for 1 s | 4.905 m | 0.21 % off |
| Slides for 2 s down 20° with friction 0.30 | 1.179 m | 1.181 m |
| Slope 20°, friction 0.38 | stays | stays |
| Bounces with 0.5, from 2 m | 0.500 m | 0.486 m |
| Stack of ten after 60 s | stands | 1 mm to the side, 4 mm lower |

## What it does not do yet

- What a script moves itself, without letting it fall, cannot be taken by hand.
- Only machines that feel their [weight](machines.md#weight-and-forces) are pushed back. The motor of any other goes on however heavy the thing in its way is, and what is caught between it and a wall can be pressed into the wall.
- A thing made of several blocks slides about 11 % too easily once it moves. At rest it holds as it should.
- A hollow or bent thing that needs more than about 64 simple pieces, such as a ring with 100 sides, is filled in. A ring with 64 sides still falls over a post. `machine-status` names those that are too much.
- When very many things fall onto each other at once, time goes slower than the clock.
