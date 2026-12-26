# Air

A level can have air. Then what falls, rolls or turns feels it by its shape: a plate falls slower than a stone, a dart turns its point to where it flies, a windmill turns in the wind, and a plane built from blocks takes off. Whether it flies well or badly depends on how it was built. Nothing in Fluint knows what a wing is.

![A plane built from blocks, in a bend. The lines on the ground are 10 m apart](images/air/plane.png)

A level without air is as empty as the moon. That is how every level begins, and there everything runs as it always did.

## Giving a level air

Select nothing. The panel "Details" shows the level then, and as soon as something in it is loose or has a joint, there is a mark **Air**.

| | |
|---|---|
| Thickness | 1.225 kg/m³ at the sea. 0.5 is a high mountain, 1000 is water |
| Wind | how fast it blows over the ground. 3 m/s moves leaves, 10 moves trees, 25 is a storm |
| Blows to | as on a map: 0 is north, 90 is east |
| Gusts | how much faster it blows at the height of a gust |
| A gust every | the time from one to the next |

The air is a part of the level. It is saved, undone and shared like everything else. It can be changed while the level plays.

What feels it is what is [loose](loose-things.md), and every [machine that feels its weight](machines.md#weight-and-forces). A motor without a strongest force keeps its speed in any wind, and a windmill needs the mark "Loose" on its hub, or nothing can turn it.

For agents there is one operation, and `machine-status` says which air there is:

```json
{"op": "set_air", "wind": [6, 0, 0], "gust": 5, "every": 8}
{"op": "set_air", "air": false}
```

## Seeing the air

Below the mark "Air" there are three more. Each is on or off by itself, and they show something while the level runs:

![The plane with arrows, with colours, with smoke lines, and with all three](images/air/seen.png)

| | |
|---|---|
| **Arrows** | one at each place where the air pushes. Longer is harder. Purple ones carry, turn or pull, orange ones only hold back |
| **Colours** | the faces are tinted: purple where the air pulls on them, orange where it presses |
| **Smoke lines** | smoke goes past the three things that the air pushes most. It is purple where it is turned aside |

Arrows and colours are exactly what moves the things, so they tell why something tips over: look at where the long arrows are, before or behind the weight.

**The smoke is an estimate.** It is worked out backwards from the pushes: who is carried by the air sends it down, and who is held back pushes it aside. Behind the ends of a wing it curls, and behind a propeller or a windmill it turns. That is how it is with real ones, but where air tears off, real smoke would whirl and this one does not. It also only shows: smoke that meets another thing does nothing to it.

What is shown belongs to you and not to the level. Others who work on the same level choose for themselves, and it is not in finished pictures. Agents can switch it for the person at the screen: `machine-air` with `arrows`, `colours` and `smoke`, each `true` or `false`.

## Building something that flies

The samples in `samples/air` are made of boxes, prisms and joints:

| | |
|---|---|
| `glider.json` | slides down a ramp of ice and glides 6 metres for each metre that it sinks |
| `plane.json` | a motor with a propeller, three wheels, and a tail on a hinge. The script `take-off` moves the tail |
| `windmill.json` | four blades that lean 20°, in a wind with gusts |
| `parachute.json` | two crates fall. One arrives with 6 m/s, the other with 20 |

What we learned from building them:

- **The weight has to be in front.** A wing carries at about a quarter of its depth. What flies must balance a little behind that at most, or it turns over. That is why there is a piece of lead in the nose of the glider.
- **A tail keeps it straight**, like the feathers of a dart. When its front edge points down a little, it holds the nose up.
- **A slow wing does not carry.** Half as fast is a quarter of the lift. The plane weighs 7.5 kg and needs about 10 m/s. Its script waits until it is faster before it climbs.
- **More than about 10° is too steep.** Then the air tears off, the wing lifts no more and is held back much harder.
- **A motor turns the plane the other way too.** So the left wing is set steeper by 1.6° than the other one, and both go up a little to the outside. Without that this plane hops, tips to the left and drops back to the ground, again and again. It still flies circles, which keeps it in the picture.
- **Three blades are better than two.** With two, a step has to be divided into about five times as many parts.

## What it does not do

**The air itself is not calculated.** There are no swirls and no streams. Each face only feels how fast and at which angle it moves against the wind. So:

- One wing does not disturb another one, and nothing flies easier near the ground.
- A propeller does not suck the air towards it. It pulls a little too hard while it stands still, and it does not blow at the tail.
- Only what belongs to the same part shelters each other. A wall does not stop the wind, and the one behind it feels all of it.
- A flap on a hinge is a plate of its own. It does not make the wing in front of it lift more, as a real one does.
- Air does not carry a balloon, and water does not carry a ship.

**Thick block wings lift more than real ones would.** A board with square edges tears the air off early. Here one is taken for a thin plate as long as it is thinner than about an eighth of its depth, and after that for something in between. If you want to know how a real wing does, build it thin, or with thin edges in front and behind.

What was measured for real things also depends on how large and how fast they are. A ball that flies fast enough suddenly gets easier through the air, and golf balls use that. Here it is always as for a ball from the hand.

## How it is calculated

1. **What is outside.** The faces of all blocks of a part are looked at together. Those that lie beside each other and look nearly the same way (25°) become one *sheet*, whoever they belong to. So a wing of ten boards is one wing. Two halves with a body between them are one too, when they fill at least 60 % of the rectangle around them. What other blocks cover is left out.
2. **Places.** Each sheet is divided into 1 to 24 places. The end of a blade is much faster than its middle, so each place has its own speed.
3. **The push.** Half the thickness of the air, times the speed squared, times the area, times a number that depends on the angle and on the shape of the sheet. A thin one is pushed as plates were in wind tunnels, a thick one as boxes, a round one as balls and bowls.

The push at a place is always against the way that this place goes through the air. So in still air it can only take energy, whatever the shape is. That also brakes turning, without a rule for it.

A step is divided into finer parts when the air could turn a speed around in one, and when blades turn far. A wing is looked at once in a step, and a fast blade twice in each part.

### Against the tables

The numbers say how many times the pressure of the wind on the area. (Tests: `AirShapeTests`, `AirTests`, `AirSampleTests`, `PlaneTests`.)

| | measured, or by the formula | Fluint |
|---|---|---|
| A cube, straight to the wind | 1.05 | 1.07 |
| A ball | 0.47 | 0.46 |
| Half a ball, hollow, open to the wind | 1.42 | 1.31 |
| The same, its round side to the wind | 0.38 | 0.41 |
| A cone of 60°, point first | 0.5 | 0.59 |
| A round disc | 1.17 | 1.14 |
| A plate 5 times as wide as deep, lift at 4° | 0.297 | 0.296 |
| The most that it lifts | 0.7 to 0.8 | 0.78 |
| Twice as fast | 4 times the push | 4 times |
| A plate of 10 kg falls, end speed | 11.80 m/s | 11.80 m/s |
| A cube of 30 kg | 21.39 m/s | 21.15 m/s |
| A ball of 15 kg | 25.74 m/s | 26.18 m/s |
| The glider: lift over drag, and metres for each metre | 4.9 to 6.2, as it lies in the air | 6.0 |
| What a motor gives for a propeller, and what the air takes | 10.53 N·m | 10.49 N·m |
| How hard that propeller pulls with its 992 W | at best 124 N | 55 N |
| 8000 pushes on shapes that move anyhow, in still air | never faster | never faster |

A long cylinder across the wind has 0.82 in the tables for slow air and about 0.3 for fast air. Fluint has 0.56 for both.

Sources: S. F. Hoerner, *Fluid-Dynamic Drag*, 1965, for boxes, balls, bowls, cones and discs. H. B. Helmbold, 1942, for how lift grows with the angle on a wing that is not endless. The best that a propeller can do is by the momentum theory of Rankine and Froude: (2ρA)^⅓ · P^⅔.

### Why not something else

| | |
|---|---|
| Fill in lift and drag by hand for each wing | what most games do. Then a wing is a thing with numbers, and not a shape |
| Calculate the air itself | right for everything, but thousands of times too slow to play |
| Each face for itself, without its neighbours | simple. But a wing of ten boards would be ten short wings, and a wing would lift far too little |
| **Faces together, with numbers from wind tunnels** | what Fluint does |

## Speed

In the optimised build, on a Mac with an M4. A step may take 8.3 ms.

| | a step |
|---|---|
| The plane with its script | 0.41 ms |
| The windmill | 0.24 ms |
| The glider in the air | 0.25 ms |
| 50 crates that fall and tumble, without air | 0.09 to 0.17 ms |
| The same in air, or in a wind with gusts | 0.6 ms |

What lies still costs nothing more. The first step looks at all shapes once: 8 ms for the 50 crates, 40 ms for the parachute, which has the most faces. A script that places such a thing while the level plays pays that then.

Showing it is not a part of the step. For each picture of the plane, arrows or colours take about 0.35 ms to work out and smoke about 1 ms. Drawing them in the window comes on top, and was not measured. When all three are off, nobody even asks for the pushes.

A level without air calculates the same as before to the last digit, and is as fast.

## For code

| | |
|---|---|
| `Air` | the component of a level: `Density`, `Wind`, `Gust`, `Every`. `LevelDocument.Air` finds it |
| `IAirflow.ShapeOf(pieces)` | what the air sees of some blocks |
| `IAirShape.PushOn(...)` | the force and the torque for a place and a speed |
| `IAirShape.HoldOn(...)` | how quickly that changes with the speed, to choose the parts of a step |
| `IAirShape.TouchesOn(...)` | the same push, place by place, for whoever shows it |
| `IMachines.AirOn`, `ILooseThings.AirOn` | all places of a level that runs, as it is now |
| `MapState.Air` | which marks the views show |

The rules are in the module `Fluint.Machines.Air`, and nothing else knows them. Another module with an `IAirflow` replaces them. Without one there is no air, whatever the level says. It can be replaced while a level runs. When Fluint began without any and one is added later, `Fluint.Machines.Bodies` and `Fluint.Machines.Engine` find it only after they are replaced too, or after a new start. That is so for everything that a module can do without.
