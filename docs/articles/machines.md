# Machines

**To put a motor on something:** press `J`, click it, press Play at the top of the 3D view. It turns or slides, and Stop puts everything back.

![The tool Motor points at a wheel: it shows the axis and which way it will turn](images/motor-before.png)

![After the click: a small card has the speed, the other way, and what it sits on](images/motor-after.png)

Before the click the part swings a little, an arrow shows which way it will go, and the line at the bottom says what it moves on. After it a small card is beside the part. Scroll over the speed to change it.

## With the mouse

There is a tool for each thing. They are at the left side of the 3D view, in the menu *Tools › Machine*, and in the panel "Machine" as long as nothing moves. `J` takes the one that was used last.

| Tool | Click | |
|---|---|---|
| **Motor** | a wheel, a bar or a box | it turns or slides by itself |
| **Hinge** | a wheel or a bar | it turns freely |
| **Slider** | a box | it slides freely |
| **Spring** | a box or a bar | pulls it back to where it is now |
| **Loose** | anything | it [falls](loose-things.md); a second click lets it stand still again. On any part of a machine it means what carries that machine: the [whole machine](#free-machines) falls and rolls. Scroll to take only the part. The hint says before the click what will fall |
| **Cable** | one end, then the other | ties them together. Around a wheel that turns it does not slip |
| **Gears** | one wheel, then the other | they turn each other. What turns on nothing yet gets a hinge |
| **Cam** | what rides, then what pushes it | it [rides on the outline](#cams) of the other one. What turns or slides on nothing yet gets its joint |
| **Fixed** | a part, then what holds it | it goes where the other one goes |

Each click is one step to undo. A tool adds to what is there already: Motor on something with a hinge puts a motor into that hinge.

Fluint finds out which part is meant, what it sits on and its axis: round things turn about their middle, a box slides on what is below it. **When it is wrong**, say it before the click:

| | |
|---|---|
| Scroll | a larger or smaller part, when it is in a group. With Cmd or Ctrl the view zooms, as ever |
| `X` `Y` `Z` | the axis. The same key again: as it was found |
| Shift-click | then click what it sits on, or empty space for the level |

When it cannot know, for example for a rod on two wheels that both turn, it asks for this second click by itself.

**On the wheel** hold `Q`, let go, and hold it again: the second page has the same tools. They are for what is under the mouse, so to point at a wheel and choose Motor there is enough. See [The wheel](wheel.md#pages).

**On the card** is what the part is on (click it to choose another thing), the speed or the stiffness (scroll over it), whether the motor goes on and on or to one place (click it, and scroll to change the place), "Other way" and "Remove". On a cam it offers a spring that presses the part on. Everything else is in Details. The card comes back when the joint is selected.

| | |
|---|---|
| Play, Pause, Stop | at the top of the 3D view as soon as the level has a joint, and in the panel "Machine". In [Render](view-looks.md#the-finished-picture) they come when the mouse is near |
| Pull and throw a machine | while it plays, drag a part with Select or one of these tools. [Time goes on](#a-hand-on-a-running-machine), and letting go throws it |
| Move a machine by hand | while it is stopped or paused, drag a part with one of these tools. Everything that is joined goes along, to an exact place |
| Select a joint | click its mark with the Select tool, easiest in the look [Blueprint](view-looks.md), or its name in "Objects" or "Machine" |
| Change it | in Details: motor and how strong it is, spring, limits, teeth, wheels. "Move to" turns the machine to an angle |
| Remove it | `Delete` |

While the level is stopped or paused, a drag with the Select tool changes the level, as always.

### When something is wrong

A small note stands at the part, in the first 3D view: one sentence, the reason, and a button that repairs it.

| It says | The button |
|---|---|
| The wheels turn, but "cart" cannot drive. | **Set it free** marks what carries the machine as loose |
| These gears do not reach each other, or are inside each other. | **Move together** moves one of them, with its axle and all that sits on it |
| A gear turns at the wrong speed. | **Count with 20** takes the number of teeth that there are |
| Something never touches its cam, or is inside it. | **Move together**, **Move it out** |
| Nothing brings it back to its cam. | **Add a spring** |
| Parts hold each other, or a joint has lost its part. | **Remove** and the name of the joint, such as Remove "teeth" |
| Nothing holds a part. | **Set it free**, **Hold it** |

- A button is one undo step. It was tried on a copy of the level before it is shown: the problem is gone afterwards, and there is no new one of its kind. Where nothing helps for sure, there is only the sentence.
- **Leave it** makes the note quiet until something about that problem changes, or until the level is opened again.
- There is one note at a time. "1 of 3" at the bottom goes to the next one.
- Nothing comes up while somebody drags, draws, drives or works inside of a block, and nothing in a finished picture.
- Wheels only count when a motor or keys turn them, they stand on the ground, and there are two of them or more. So a crane, an engine or a winch may stand still without a note.

## What it is

A mechanism in a level can run: a crank turns, a piston goes up and down, gears turn each other in the exact ratio of their teeth. You join parts with **joints**, put a **motor** on one of them and press Play. Stop puts everything back. Running never changes the level.

![An engine that lifts a weight, at rest](images/machine-rest.png)

![The same engine after 3.4 seconds](images/machine-running.png)

This is exact motion. A machine can also feel its [weight](#weight-and-forces): then motors can be too weak, pendulums swing, and [loose things](loose-things.md) push back. A machine that is not joined to the level is [free](#free-machines): it falls and rolls as a whole. Parts of one machine do not push each other when they touch, except where one [rides on the outline](#cams) of another.

## Joints

| Kind | |
|---|---|
| Hinge | the part turns about the axis. Can have a motor (turns per minute, N·m) and limits (degrees) |
| Slider | the part moves along the axis and does not turn. Motor in metres per second and N, limits in metres |
| Fixed | the part is held by the other one |
| Gears | two gears turn in the ratio of their teeth. The other one can be a ring with its teeth inside |
| Cable | a tight cable from one wheel to another, or tied to a part |
| [Cam](#cams) | the part rides on the outline of the other one, which only pushes it |

- A **part** is an object or a group. It moves when a hinge, a slider or a fixed joint says so. Everything else stands still, unless it is [loose](loose-things.md).
- Gears, cables and cams only say how two parts depend on each other. Each part still needs its hinge or slider.
- Angles and places count from where the part is at rest. An angle goes on after a whole turn: 720 is two turns. Turning is positive counter-clockwise when the axis points at you.
- The teeth do not push. The ratio is exact, and the teeth are only for the eye. `machine-check` says when they run into each other.
- The editor draws a [spring](#springs) as a thin zigzag that gets longer and shorter with it, and the spring of a hinge as a spiral around the axis that is wound up and let go. A spring in the level is only a force, so the zigzag ends at the nearest thing along the axis that the part moves on. Render and exports do not have it.
- A cable does not get longer and never hangs loose. The editor draws a thin line for it, but pictures and exports only have the blocks of the level.

A joint is an object with a name. It belongs to its part, so it is moved, turned, copied and deleted with it. A copy of a machine is a machine of its own. When something is deleted that a joint holds on to, the joint goes too, and the answer says so. The same happens to the joints of a group that is taken apart. In a [shared level](multiplayer.md) one person can delete what another one joins at the same moment: then the joint stays and says what is missing.

Copies of [prefabs](prefabs.md) can be parts. Joints *inside* a prefab do not run in its copies.

## Cams

![Three cams on one shaft. The middle one turns so fast that its follower has lifted off](images/cam-shaft.png)

A part on a hinge or a slider can ride on the outline of another part that turns or slides. What turns does not have to be round: an egg, a heart, a wedge or a ring with a groove all do.

- **The outline is the block itself.** It is cut in the plane in which both are, so it does not matter how the block was made: drawn, cut or put together. When the block changes, the outline does too.
- **The part touches with its own shape.** That is cut in the same plane, and nothing has to be chosen: a plate is a flat end, a cylinder is a roller or a round end, and a tip is a tip. They touch where the two shapes really do. A roller does not turn by itself, because there is no friction.
- **Round is round.** A round block is made of flat sides, and a part would rattle over each corner. Where the block is meant to look round, the part rides on the round shape through its corners. Corners that one sees stay sharp.
- **It only pushes.** Nothing pulls the part back but its weight, a [spring](#springs) or something else that is joined with it. In a machine that feels its weight, a part whose spring is too weak lifts off when the cam turns too fast, and lands again. It lands without bouncing.
- **In a machine that does not feel its weight the part always lies on the outline.** It cannot lift off there, and Details says so.
- There is no friction between the two.

Details and the panel "Machine" say how hard the outline pushes, or how far the part has lifted off. The mark in the views is a ring with a bar on it, and the bar is higher while they do not touch.

A drawn outline is as smooth as its points are exact. Give them with five digits after the point or more. With only four, a fast follower feels the rounding.

## Weight and forces

![Two winches with three crates each, at rest](images/winches-rest.png)

![After 7 seconds the weak winch on the left has given up at the third crate, and the strong one has lifted all three](images/winches-running.png)

**A machine feels its weight as soon as one of its parts is marked as [loose](loose-things.md), one of its motors has a strongest force, or one of its joints has a [spring](#springs).** A machine is everything that is joined with each other. In it:

- Every joint without a motor gives way: a pendulum swings, a door with a slanted hinge falls shut, a weight on a cable turns its drum.
- A motor without a strongest force still keeps its speed exactly, whatever it takes. With speed 0 it holds.
- A motor with a **strongest force** gives at most that: N·m for a hinge, N for a slider. When it has too much to do it becomes slower or stands still, and it goes on when the load is gone. It is never pulled backwards, as if it had a brake.
- Loose things push back. A crate on a lift is as heavy for the motor as it is, and what is caught between a ram and a wall stops the ram.
- The end of a joint is a stop. A motor with a strongest force presses against it, and one without pauses the run and says so.
- **Friction** is always the same against the movement, and what it takes to begin to move. **Damping** grows with the speed. Both are 0 when nothing is said, and Details shows them only here.

All other machines move exactly as before, and nothing holds them back. How heavy a part is follows from its blocks and the `density` of their [materials](loose-things.md#how-heavy-how-smooth-how-bouncy), the same as for loose things. Without one it is as heavy as water.

While it runs, Details, the panel "Machine", `machine-status` and `machine-read` say what a motor gives now, the most it has given so far, and the load on each joint. For gears that is the force between two teeth, and for a cable how hard it is pulled. Each is the middle of one step, so a hit shows as a large number for a moment. A cable stays tight even when it would have to push. Then its load is less than 0.

A script or a program that sets the speed of a motor does not make it stronger. It gets to the new speed as fast as its strongest force allows.

When the level has [air](air.md), such a machine feels that too: a propeller pulls, a windmill turns, and a pendulum swings less and less.

### Free machines

![A cart rolls down a hill towards a pile of crates](images/free-rolling.png)

![It has gone over the bump and into the pile, and some of the crates lie on it](images/free-crash.png)

**Mark what carries a machine as [loose](loose-things.md), and all of it falls, tips and rolls.** What carries it is the part that the joints sit on and that no joint moves itself: the bed of a cart, not its wheels. There is no other switch. The tool **Loose** finds it by itself, whichever part you point at. As long as it is not marked it stands still, and the wheels only spin in the air. `machine-status` and the panel "Machine" say that then, and what to mark (`stands_still`).

- The joints stay as exact as in any other machine: a wheel never leaves its axle, however hard the hit.
- Its parts touch the level, surfaces, loose things and other machines, with the friction and the bounciness of their [materials](loose-things.md#how-heavy-how-smooth-how-bouncy). Parts of the same machine do not touch each other.
- What looks round rolls on a true circle, not over the corners of its sides. A ball still has corners.
- A motor in it drives it. A wheel pushes it forward with friction, and spins when it gets more force than that. A motor always pushes back on what holds it.
- What drives and what holds sideways share one grip. A wheel that spins or is locked hardly holds sideways any more, so a cart that drives off too hard or brakes too hard in a bend slides out.
- What rolls comes to rest by itself, because the ground holds it back a little: `rolling` of the [material](loose-things.md#how-heavy-how-smooth-how-bouncy). On a slope that is too gentle to roll down it can still creep, a few millimetres in a second. A brake holds it.
- A [hand](#a-hand-on-a-running-machine) can take any part of it, and throws the whole machine.
- When nothing moves for a second it falls asleep and costs nothing. What comes near it wakes it, and so does ground that goes away. One with a motor that should turn never sleeps.
- [Keep it like this](loose-things.md#with-the-mouse) leaves the whole machine where it is, with its joints at rest.

Machines that are joined to the level still pass through what stands still, so all of them run as they always did.

![The same cart with a motor climbs a hill](images/free-climbing.png)

### Springs

![Two weights on springs, and a flywheel whose motor has let go](images/springs-and-flywheel.png)

A hinge or a slider can have a spring. It pulls the part to one place, and twice as far away it pulls twice as hard.

- **Stiffness** says how much harder: N·m for each degree of a hinge, N for each metre of a slider.
- **Relaxed** is the place where it does not pull, counted like the limits. It may be beyond a limit. Then the spring presses the part against that end.
- A spring makes the whole machine feel its weight, and Details says so. A motor that always keeps its speed still does, and it has to work against the spring.
- Without friction and damping it swings for ever.

In the picture each ring is a part with a spring of its own, eight in a row.

### A motor that lets go

A motor with a strongest force also brakes: what wants to be faster than its speed has to be stronger than the motor. With **Lets go above** it gives up as soon as the joint is faster than that in the direction of the motor. Then it no longer drives and no longer brakes, as a starter that has done its work.

- When the machine gets slow again, the motor stays away. It takes hold at the next Play, or when it is given another speed.
- When "Lets go above" is less than the speed of the motor, it brings the machine there and lets go by itself.
- A motor without a strongest force always keeps its speed, so it cannot let go.

### A motor that goes to a place

A motor can go to an angle or a place and stay there: "Goes to a place" in Details, or a click on "on and on" on the card. The speed is how fast it goes there.

- With a strongest force it slows down before it gets there and does not go past. When something is stronger it gives way, and comes back as soon as it can. That is what steers, lifts and grips.
- Without one it goes there evenly, and nothing moves it away.
- Beyond a limit it stays at that end. It never lets go.
- While the level plays, a script (`set-motor-place`), a command (`machine-place`) or `IMachines.SetPlace` gives it another place.

### Brakes

A brake is friction in a hinge or a slider that changes while the machine runs: `set-joint-friction` in a script, `machine-friction`, or `IMachines.SetFriction`. 0 lets go. With enough of it the wheel stops turning and slides, and then the ground brakes and not the hinge. A motor with speed 0 and a strongest force does the same for good.

### Driving with keys

A hinge or a slider can listen to keys while the level plays. Click **Keys** on the card of the joint, and it has a usual pair:

| The joint | Keys |
|---|---|
| A hinge that lies, or a slider that lies | W and S, with the speed of its motor and the same backwards |
| A hinge that stands, or a motor that goes to a place | A and D, to 30° or to its place, and to the other side |
| A slider that stands | Up and Down |

The motor itself gets speed 0, so it holds still when nothing is held. "Other way" turns the keys around. In Details each key can be another one, and it can run the motor at a speed, let it go to a place, or brake the joint. Keys that are held together add up: W and S together hold still, and a key for more speed can be added to W.

To drive, press Play and click the machine. **The keyboard then belongs to it**, and the view goes along behind it, see [going along](moving-around.md#going-along). A line at the top of the view says what is taken over, and with which keys. **Esc** gives the keys back, and Stop puts everything back. Menus and everything with Cmd or Ctrl work as always.

- One click takes the whole machine over: everything that joints hold together. Two machines on one floor are two.
- A joint without a motor gets one without a limit as long as its key is held. For a cart give the motor a [strongest force](#a-motor-that-goes-to-a-place), or its wheels only spin.
- Nothing is smoothed: a key is held or not. How gently it goes is a matter of the motor.
- A script hears keys too, with the box [`is-key-held`](scripts.md).
- What was held in which step is part of the run. The same keys in the same steps always give the same result, and `machine-run` to an earlier time presses them again.

`course.json` in `samples/machines` has a blue cart to drive (W, S, A, D, and Space brakes) beside the one that drives itself. `crane.json` lifts crates: A and D turn it, W and S move the trolley, Up and Down the hook, and Space opens the grip.

### A cart that drives itself

![A cart with springs climbs a hill, and bumps and ice lie on the way back](images/course.png)

`samples/machines` is a project, and `course.json` in it has all of this in one cart. Its script `drive` goes from marker to marker, over a hill, around a bend, over bumps, over ice and around the other bend.

- **Springs.** Each wheel at the back and the beam at the front sits on a slider with a spring and damping, so the bumps lift the wheels and hardly the bed.
- **Steering.** One motor goes to an angle. A rod joins both front wheels, and the arms that it holds point to the middle of the back axle. So the wheel on the inside turns further than the other, as the smaller circle needs it.
- **Brakes.** The script puts friction into all four axles when the cart is faster than the marker says.
- **Grip.** Rubber, asphalt and ice are [materials](loose-things.md#how-heavy-how-smooth-how-bouncy) of the project and differ in `friction`. Set `Hurry` of the script to 2.2, and the cart slides out of the first bend and into the crates.

Wide wheels are hard to turn: both edges have to slide on the ground. Up to grip × weight on the wheel × half its width is needed, so give the motor that steers enough force. When it is too weak the cart goes straight on.

## A hand on a running machine

While the level plays, you can take everything that moves: a crank, a pendulum, a [loose crate](loose-things.md), and what a script has made and let fall. Drag it with Select or with Joint, in any view and any look, also in [Render](view-looks.md#the-finished-picture). Time never stops for that, and nothing in the level changes.

- **It is held at the point under the mouse.** A line shows where. In a flat view this point is as deep as the middle of the thing.
- **Letting go throws it.** The point leaves with the speed that the mouse had in the last 0.07 seconds. A mouse that has rested throws nothing. On joints the point gets what they allow: a wheel spins, a slider slides, and everything that is joined goes along.
- **Not faster than 25 m/s and ten turns a second**, so that nothing comes through a wall.
- A click without a drag still selects.
- A level with nothing but joints can play too, without a motor and without anything loose. Nothing moves until you take it. Only where the joints leave nothing free, Play says so.
- When the copies of a [repeat](repeat.md) are loose by themselves, the mouse takes each of them. `machine-fling` can only name the block that is repeated.

What happens then depends on the machine:

| | While it is held | After letting go |
|---|---|---|
| It feels its [weight](#weight-and-forces) | the hand is one force among the others. Stops and loose things push back, and a motor with a strongest force works against it | it goes on with its speed, its weight and its motors |
| It has an exact motor | the motor lets go | the motor brings it back to its own speed smoothly, in one second. From then on it is exact again |
| Nothing drives it | | it coasts and comes to rest. After 1.5 seconds a third of the speed is left |

The end of a joint stops a thrown machine and does not pause the run. When an exact motor has its speed back and then presses against that end, it pauses and says why, as always.

All these numbers are in one place, `HandFeel` in `Fluint.Layer`.

What puts a machine exactly somewhere still pauses the run: `machine-drive`, and `IMachines.Drive` and `Drag` for programs. An exact place has no speed that anything could go on with.

## While it runs

- Time goes in steps of 1/120 s, however fast pictures are drawn. **The same run always gives the same result.** On a slow computer the machine gets slower, not less exact.
- What moves is not part of the level: it is not saved, not undone and does not mark the level as changed. Saving while it runs saves the machine at rest.
- When you change the speed of a motor, or something that stands still, the machine goes on with it. Any other change to a joint or a moving part stops the machine and puts it back, and your change stays.
- When an exact motor comes to a limit, or parts block each other, it pauses and says why.
- In a shared level everyone runs the machines for themselves.

## For agents

Joints are made with `level-edit`. No window is needed.

```json
[
    {"op": "create_joint", "kind": "hinge", "name": "crank", "part": "crankshaft", "on": "frame", "speed": 60},
    {"op": "create_joint", "kind": "gears", "part": "pinion", "on": "big-gear"},
    {"op": "set_joint", "joint": "crank", "least": -90, "most": 90},
    {"op": "set_motor", "joint": "crank", "speed": 30},
    {"op": "set_motor", "joint": "crank", "strongest": 200},
    {"op": "set_motor", "joint": "crank", "lets_go": 40},
    {"op": "set_motor", "joint": "crank", "to": 30},
    {"op": "set_motor", "joint": "crank", "endless": true},
    {"op": "set_key", "joints": ["crank"], "key": "W", "speed": 60},
    {"op": "set_key", "joints": ["crank"], "key": "Space", "friction": 100},
    {"op": "set_key", "joints": ["crank"], "key": "W", "remove": true},
    {"op": "set_joint", "joint": "crank", "friction": 2, "damping": 0.1},
    {"op": "set_joint", "joint": "crank", "stiffness": 0.5, "relaxed": 90},
    {"op": "create_joint", "kind": "cam", "part": "lifter", "on": "egg"}
]
```

For a wheel, a bar or a box the part is enough: `{"op": "create_joint", "part": "wheel", "speed": 30}`. What it sits on and its axis are found as for a click, and a warning in the answer says what was found. When it could be one thing or another, or the part has a joint already, nothing is made and the answer says what to give.

A cam needs only `part`, what rides, and `on`, what has the outline. Both need their hinge or slider first: from those follows the plane in which they touch. Name the single block when a group has several cams on one shaft or a round end of its own.

A hinge with `on` but without `at` and `axis` goes where both parts have something round on one axis. Teeth are counted when they are left out. `strongest` 0 is as much as it takes, `lets_go` 0 is never, `to` lets the motor go to a place and hold it until `endless` lets it go on and on again, and `stiffness` 0 takes the spring away. `set_motor` with nothing but the joint takes the motor away. `delete` removes a joint, and `arrange` renames it.

| Command | Access | |
|---|---|---|
| `machine-status` | Read | all joints with angle, place, speed, motor and forces, how many things are loose, and what is wrong |
| `machine-check` | Read | the same, and [runs a copy of the machine](#checking-a-machine) for a while to find parts that run into each other |
| `machine-axes <object>` | Read | the round edges and holes of an object |
| `machine-play`, `machine-pause`, `machine-stop` | Write | in time with the clock |
| `machine-run --to 10` | Write | to an exact time, as fast as the computer can. Or `--for 2.5` from now. The window goes on drawing, so you see it run. Whoever moves, plays or stops the machines meanwhile ends it |
| `machine-read <joint>` | Read | the exact angle or place, the speed and the forces. With `--object crate` where an object is now |
| `machine-keep` | Write | writes where the [loose things](loose-things.md) lie, and [what scripts have done](shared-values.md#play-stop-and-keeping-it), into the level |
| `machine-drive <joint> <value>` | Write | turns the joint to an angle or moves it to a place, and everything else along. Pauses the run |
| `machine-fling <object> --speed 0 4 0` | Write | [throws](#a-hand-on-a-running-machine) a part, a loose thing or what a script has made, while the run goes on. `--at` says at which point |
| `machine-speed <joint> <speed>` | Write | another speed until Stop, without changing the level |
| `machine-place <joint> <to>` | Write | lets the motor go to a place and hold it until Stop |
| `machine-friction <joint> <friction>` | Write | another friction until Stop, as a brake does |
| `machine-keys` | Read | which [keys](#driving-with-keys) move which joints, what is taken over, what is held, and what was pressed when |
| `machine-take <object>` | Write | takes a machine over. Without an object it is given back |
| `machine-press --keys W A --for 2 --after 1` | Write | holds keys at an exact time of the level. Several calls plan a whole drive, and then `machine-run` drives it. Without `--for` they are held until the next call |
| `map-follow <object>` | Write | lets the view of the person [go along](moving-around.md#going-along). Without an object it ends |

`level-picture` shows the parts where they are now. `level-check` has the problems of joints too: gears that are too far apart for their teeth, joints with a missing part, and joints that hold each other so that nothing can turn, and parts without a weight in a machine that needs it. For cams: a part that never gets to its outline or is inside it at rest, that leaves the plane of the outline, or that nothing brings back. A part that rests on the round piece of its cam stands still for a while, and that is no problem. A joint that only stands at its turning point, such as a piston at the end of its way, is not one of them. An exact motor on that joint cannot start from there, and Play says so.

### Repairing a machine

`level-check` and `machine-check` give each problem a code, and say what can repair it. `level-repair stands_still` does the first repair; `--repair hold` chooses another one, and `--objects cart` says which, when several have the same problem. It is one undo step, and the same as the button in the note.

### Checking a machine

`machine-check --seconds 4 --looks 48` runs four seconds and looks 48 times for parts that are inside each other. It does that with a copy of the level, beside the window: nothing moves in the views, and you can go on editing and playing. A part on a cam only touches it, and is named when it sinks in deeper than that. When the level has changed or was closed meanwhile, the answer says so; it is then about how the level was when the check began. An agent that does not want the answer any more can cancel it.

An engine with 13 moving parts and 21 joints takes about a second for this.

`samples/machines/engine.json` is the engine above as operations for `level-edit`, `samples/machines/two-winches.json` the two winches, `samples/machines/springs-and-flywheel.json` the springs and the flywheel, `samples/machines/cam-shaft.json` the cams, `samples/machines/four-pistons.json` an engine with four pistons, eight valves on cams and springs, and `samples/machines/cart-on-a-hill.json` and `samples/machines/cart-with-a-motor.json` the two [free machines](#free-machines). `samples/machines/course.json` is [the cart that drives itself](#a-cart-that-drives-itself), and needs the materials and the script beside it: open the folder as a project.

## For code

`ILevelRunner` lets a level run, with or without a window, and `IMachines` is about its joints:

```csharp
runner.RunTo(level, 10);                            // Ten seconds, as fast as the computer can.
while (!runner.RunTowards(level, 20, atMost)) { }   // The same in pieces, so that a window can draw between them.
var angle = machines.Read(level, crank).Value;      // In degrees.
machines.SetSpeed(level, crank, 30);                // Until Stop; the level still says 60.
machines.Drive(level, crank, 90);                   // To an exact place. Time stands still.
hand.Fling(level, level.Motion.MoverOf(wheel)!.Value, rim, new Vector3(0, 4, 0));   // And this goes on.
runner.Stop(level);                                 // Everything is back in its place.
```

| | |
|---|---|
| `Joint`, `Motor`, `JointLimits`, `JointResistance`, `JointSpring`, `GearPair`, `Cable` | the components in the level |
| `IMatter` | how heavy something is, where its middle is and how hard it is to turn |
| `ILevelRunner` | the clock: Play, Pause, Stop, for machines, [loose things](loose-things.md) and [scripts on objects](scripts.md#on-objects-and-in-prefabs) |
| `IMachines` | moves, reads and checks |
| `ILevelHand` | holds, lets go and throws whatever runs. It writes that into `LevelMotion`, and each mover does it for its own parts, so a hand holds on when a module is replaced |
| `LevelMotion`, in `LevelDocument.Motion` | where the parts are now. Whoever shows a level asks it: `PoseOf(entity, atRest)` |
| `IRoundEdges` | finds round edges, holes and teeth in a block |
| `IOutlines` | says where two parts touch in a plane, and how far apart they are |

`LevelMotion` is plain data in `Fluint.Layer`, so a machine goes on when the module that runs it is [replaced](module-hot-swap.md).

A run belongs to the level it is in, and the level to one thread. So something that takes long, such as `IMachines.Overlaps` again and again, takes a `LevelDocument.CopyToRead()` to another thread and lets the copy run there.

The views draw a part that moves like a [copy](drawing.md): its shape goes to the graphics card once, and then only its place.

Two contracts of the map editor are new and not only for machines: `IMapOverlay` shows something in the views whatever tool is active, and `IObjectDetails` adds a section to Details for components of a module.

## How it is calculated

Every part hangs on another one by one joint, back to the level. So one number per joint, an angle or a distance, says where everything is. The joints that are left over close loops, such as crank, rod and piston. They, the gears and the cables are equations between those numbers.

At each step the motors give their numbers from the time that has gone by, not from the step before. The others are solved so that all equations are true. Gears are plain sums and need no solving. Nothing is added up from small movements, so **no error can grow**, however long it runs. All of this is in double precision.

When there are more joints than are needed, such as two rails for one drawer, the superfluous ones are left out as long as they agree. When they do not, the message names them.

### Parts inside each other

Two parts are compared by the exact volume that they share. Seen from above, each triangle of a block stands on a column. The columns under faces that look up count, those under faces that look down count less than nothing, and what is left is the block. Two columns share a piece of the plan and the height above it, which is a short calculation. So round parts with a thousand triangles, one in the other like a piston in its bore, take a few thousandths of a second. A pin is always a little inside of its hole; what two parts share at rest is known and does not count.

### With weight

The equations of motion are written in the same one number per joint, together with the mass, the middle and the inertia of each part. So gears keep their ratio and nothing drifts here either: only how fast the numbers change is calculated from forces. A step has four parts, each with the method of Runge and Kutta.

What works suddenly or only up to a limit is found for all at once in each of those parts: motors with a strongest force, friction, stops, hands, and the points where loose things touch a machine. (*A mixed linear complementarity problem.*) So a crate that meets a wall stops the motor behind it in the same moment, and not one step later.

A free machine has six more numbers: where the part that carries it is, and how that is turned. Everything else is the same. All that touches it is solved together with its joints. It stands on more points than it needs, and nothing says how four wheels share a weight that three could carry. So each point gives way a little, by a ten-thousandth of how light the machine is there. (*A semi-smooth Newton method, and a proximal point method around it where that goes in circles.*) What nothing touches moves its common middle exactly like a stone.

A spring is not among them, because it has no limit and nothing sudden. It is one of the forces in the equations of motion, so it is as exact as weight.

### Cams

The plane cuts both blocks. Where [the shading](view-looks.md#what-is-round) sees something round, the cut becomes a smooth curve through the corners: a circle where they lie on one, else a curve whose bend changes evenly too. (*A cubic spline, cut into pairs of bows.*) So an outline has only straight lines, bows and corners, and where two of those are nearest to each other has a formula. Nothing is searched for step by step. A cam begins where it touched last time, and leaves out all pieces that look the other way or are farther away than what it has found already. The answer is the same as if it had compared all of them.

Without weight, "they touch" is one more equation between the numbers of the joints. With weight it is a push that can only be 0 or more, and it is found together with the stops and the weak motors. So the part lifts off by itself, exactly when it would have to be pulled.

### Fast machines and stiff springs

Four parts of a step are enough for what is slow. At 6000 turns a minute a crank would turn 75° in each of them. So a machine divides each part further, for itself, and as often as it needs:

- No hinge turns farther than **2°** in one piece. Only hinges for which the angle matters count: cranks, pendulums and whatever has other joints on it or under it. A balanced wheel on something that stands still is the same at every angle, and may be as fast as it likes.
- No spring gets farther than **a 63rd of a swing** in one piece. How fast it could swing follows from its stiffness and from how heavy that is which it moves.

How many pieces it takes follows only from where the machine is and how fast. So the same run still always gives the same result. A machine without springs whose cranks turn less than 160 times a minute makes four parts, as ever.

There are at most 256 parts in a step, which is enough for a crank at 10,000 turns a minute. There are fewer when loose things touch the machine in more than nine points. A machine that would need more goes on, but less exactly, and `machine-status` and the panel "Machine" say so (`too_fast`). A spring so stiff that it would explode pauses the run and says why.

Loose things that touch such a machine go along with it piece by piece. Among themselves they still have four parts.

| One step of 1/120 s, which is 8.3 ms | Parts | Time |
|---|---|---|
| Four cranks with rods and sliders at 60 turns a minute | 4 | 0.07 ms |
| at 600 | 16 | 0.3 ms |
| at 3000 | 76 | 1.6 ms |
| at 6000 | 152 | 3.1 ms |
| at 6000, and eight stiff springs beside it | 152 | 3.4 ms |
| at 10,000 and more | up to 256 | 4.5 ms |
| The sample with three cams at 120 | 4 | 0.25 ms |
| A free machine with four wheels and two motors, on a floor | 4 | 0.22 ms |
| Ten of them | 4 | 2.1 ms |
| One of them that pushes 50 crates | 4 | 2.8 ms |

The engine with four pistons, eight valves on cams and their springs (`samples/machines/four-pistons.json`) takes 0.9 ms a step at 30 to 120 turns a minute, 3.6 ms at 600 and 6.2 ms at 1200.

(On an Apple computer, release build.)

From the tests:

| | Formula | Measured |
|---|---|---|
| Pendulum, 2° to each side | 2.0129 s | 2.0129 s |
| Pendulum, 160° to each side | 4.0405954 s | 4.0405953 s |
| Double pendulum, energy after 60 s | stays | 0.00008 of 220 J off |
| Weight on a drum, falls in 1 s | 2.943 m | 2.943 m |
| Arm that a weak motor lifts | stands at 30° | 30.1° |
| Gears 10:40 and 40:10 | 19.62 and 313.92 N·m | the same |
| Lift with one crate and with four | 2040.48 and 2275.92 N | the same |
| Weight on a spring, one swing | 0.7947671 s | 0.7947671 s |
| Wheel on a turning spring, one swing | 0.8573002 s | 0.8573002 s |
| Weight on a spring, energy after 60 s | 2.5 J | 2.500000 J |
| Stiff spring on 125 g, 101 swings in a second, energy after 60 s | 250 J | 249.0 J |
| Crank, rod and slider at 6000 turns a minute, place of the slider | | off by less than 0.000001 mm |
| The same, force in the pin of the slider | up to 2473 N | 0.01 N off |
| The same without a motor, energy after 10 s | 330.531 J | 0.002 J off |
| Flat end on a round cam, without weight: a sine | | off by less than 0.00001 mm |
| The same with a spring at 30, 600 and 3000 turns a minute | | off by less than 0.00001 mm |
| The same, how hard the cam pushes at 30, 600 and 3000 | up to 106, 943 and 16864 N | 0.06, 1.4 and 22 N off |
| Roller on a round cam | | off by less than 0.00001 mm |
| Roller on a drawn cam with a rest | | off by less than 0.02 mm |
| Flat end with a weak and with a stiff spring lifts off | at 398.4 and 2145.7 turns a minute | touches at 99% of that, and is off at 101% |
| Cam that turns freely under a part with a spring, energy after 60 s | 3.87 J of swing | 0.002 J off |
| Wheel 8 s after its motor has let go, slowed by friction | 154.3 turns a minute | 154.4 |
| Free machine falls for 2 s | 19.62 m | 19.62000 m |
| Four wheels roll down 10° for 3 s | 6.68641 m | 6.68642 m |
| Pendulum on a sledge without friction, common middle after 30 s | stays | off by less than 0.000001 mm |
| Two joined bodies tumble in the air, energy | stays | 0.00002 of 109168 J off |
| Body on a spring on a rolling cart, lowest point | 117.71 mm | 117.73 mm |
| Two bodies on a spring in the air, how far apart after 1 s | 176.365 mm | 176.365 mm |
| Two free machines and a crate collide, momentum | stays | 0.00003 of 1812 kg·m/s off |
| Free machine bounces with 0.6, from 2 m | 0.720 m | 0.726 m |
| Cart drives off with two wheels, speed after 1.5 s | 1.9771 m/s | 1.9771 m/s |
| The same with wheels that spin; the weight goes to the back | 2.6680 m/s² | 2.6680 m/s² |
| Way to stand from 7.96 m/s with locked wheels | 4.6092 m | 4.6092 m |
| Steepest slope it climbs with two wheels | 19.98° | goes up at 95% of that, slides back at 105% |
| Drives with 90% and is pushed sideways with 70% of its grip, slides with | 0.0395 m/s | 0.0389 m/s |
| Most that it holds in a bend of 8 m | 100% of its grip | 94%, and it goes wider before that: 8.3 m at 73%, 9.7 m at 92% |
| Rolls to rest with 0.01 | 13.1348 m | 13.1354 m |
| Brakes of 80 N·m | 3.5149 m/s² | 3.5149 m/s² |
| Motor goes to 60° with a weight | 60° | never more than 60.0000° |

### With a hand

A hand is a spring with a strongest force, at one point of one part, and a throw is one push that gives this point its speed. Both are solved together with the stops and everything that touches. A machine without weight is calculated in the same way as long as somebody has it, only without gravity. Its motors then get their speed back along a smooth curve, and at the end of that they count from where they are.

| A mouse that goes for 0.08 s with | 2 m/s | 5 m/s | 10 m/s |
|---|---|---|---|
| a loose crate leaves with | 1.94 | 4.94 | 9.94 |
| the point on a wheel, which turns away from the direction of the mouse meanwhile | 1.98 | 4.80 | 8.64 |

### Why not a physics library

Libraries for games, such as [BepuPhysics](https://github.com/bepu/bepuphysics2), were made for thousands of things that fall and collide:

| | Joints solved exactly (this) | A library such as BepuPhysics |
|---|---|---|
| Where things are | follows from the joints | is added up from speeds in small steps, and joints pull parts back when they drift |
| Closed loops, planetary gears | exact, after ten hours too | a little soft. How much depends on masses, step and number of tries |
| Precision | double | single |
| Gear ratios | exact | as a constraint between speeds, so angles can creep |
| Two motors against each other | can be named | something gives way |
| Falling freely, stacking, colliding | not at all | what it is made for |
| Size | a few thousand lines of our own | a dependency |

So a library is the wrong tool for machines and the right one for [loose things](loose-things.md) that fall. The two work side by side: the library finds where they touch. For a machine that feels its weight, the engine for machines then finds how hard they push each other. All others push loose things as bodies whose movement is given.

## What it does not do yet

- One part of a machine does not shelter another one from the [air](air.md). The load of parts that are fixed to each other is told without the push of the air on each.
- Parts of one machine do not touch each other, except where a cam says so. A machine that is joined to the level touches only loose things and free machines, not the level.
- A free machine that pushes into a heap touches so much at once that a step can take ten times as long as before. A cart in fifty crates takes 3 ms, and 6 ms in the moment of the hit. With more than 53 points at once the pushes are only found nearly.
- A wheel grips fully or slides. Rubber that creeps a little before it slides, and grips a little less when it does, is not there.
- What holds back rolling is only felt by round parts of free machines, not by loose things.
- Hard wheels without springs jump over steps when they are fast, as they would. A cart that drives with 10 m/s over steps of 2 cm goes up by 40 cm.
- What rides on a cam has no friction there, does not bounce, and touches in one plane only.
- A motor that a key has let go of holds still, so a cart does not roll on. Nothing coasts yet.
- A click only takes over what has keys on its joints. When only a script listens to keys, select the thing and press Shift+F.
- In a shared level everybody runs the level for themselves, so nobody sees the others drive.
- Nothing bends or breaks. Springs are only in joints.
- A stack of more than twelve things on a machine is not felt all at once: the ones further away are felt a quarter of a step later.
- An exact motor that presses something against a wall wins, and the thing is pressed into the wall. Give it a strongest force.
