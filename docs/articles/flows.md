# Flows

A flow is an automaton or a simulation, built of boxes that are joined by wires. It works on the objects of a level, on a grid of cells, or on both. The engine knows nothing about houses, fire or water; that is what the boxes and wires are for.

```
flow-boxes                      what a flow can be built of
file-write flows/life.flow ...  write one
flow-check life                 what is wrong with it
flow-start life --speed 1       play it on the open level
flow-status                     how it is doing, and what went through every wire
flow-step, flow-pause, flow-play, flow-change, flow-restart, flow-stop
```

A person draws flows in the [flow panel](flow-panel.md), and `flow-edit` changes one box by box without writing the file anew.

`samples/flows` has Conway's Game of Life, and ants that walk each at their own speed and leave trails. The others are for growing an object that stays alive; see [Living things](living-things.md) and [The brush](brush.md).

## A flow is a text file

```json
{"fluint_flow":1,"about":"Cells come alive by chance.","beat":0.5,"grid":{"size":[32,1,32],"cell":1,"edge":"empty","layers":{"alive":"small"}}}
{"name":"every cell","box":"cells","to":{"out":["dice.in"]}}
{"name":"dice","box":"chance","set":{"of":0.01},"at":[200,0],"to":{"yes":["write.in"]}}
{"name":"write","box":"write-cells","set":{"layer":"alive"},"at":[400,0]}
```

The first line is about the flow, then there is one line per box, sorted by name, so that Git shows what was changed. `at` is the place on a drawing and has no meaning for the run.

| First line | |
|---|---|
| `beat` | seconds between two beats of the clock that all boxes without a `when` wire share |
| `grid.size` | cells to the east, up and to the south: `[64,1,48]` is flat, `[64,48,1]` stands, `[32,32,32]` is a cube |
| `grid.at`, `grid.cell` | the corner in the level, and the size of a cell in metres |
| `grid.edge` | `empty`, or `wrap`: what leaves on one side comes in on the other |
| `grid.layers` | names, each `small` (0 to 255), `whole` or `number` |
| `settings` | for a flow that is used as a box or grows something: its settings and their defaults, used inside as `"$name"` |
| `takes` | for a flow that grows something: what it can grow from, of `point`, `line`, `area` and `volume`. Without it, a point |

**A box holds C# or more boxes.** Another flow is used by its path, `"box":"flows/spread.flow"`. Its `input` and `output` boxes are its ports. From the outside there is no difference.

## Time

- A tick is everything that happens at one exact moment. All boxes of a tick see the state before it, and all their changes happen together at its end.
- Things on the same clock therefore change at once, as in the Game of Life. That is what `clock` and the beat are for.
- A thing gets a clock of its own by going through `wait`. The ants go round in a circle through a `wait` of a different length for each. They act in the order of time, and one that comes later sees what the earlier ones did.
- When two of them wake at exactly the same moment, that is one tick again, and neither sees the other's change.
- Both ways work in the same flow, because there is only one line of moments.
- If two want something different for the same thing or the same place, the seed decides.
- Wires may lead in a circle only through a box that waits.

The same flow on the same level with the same seed gives the same result to the last bit, on one core and on all of them. `fingerprint` in `flow-status` is a short text to compare.

## Changing a flow while it runs

A change in the [flow panel](flow-panel.md) or with `flow-edit` counts by itself. After the file was changed in another way, `flow-change` reads it again. The new rules count from the next tick, never in the middle of one. The grid, the objects, the time and what waits stay. A new box starts fresh. What was waiting for a box that is gone goes with it. If the file has a mistake, the run goes on with the last rules that worked, and the answer and `flow-status` say what is wrong.

The size, the place and the edge of the grid cannot change this way, because the cells would lose their places. Layers can be added and removed.

`flow-restart` puts the level back to how it was before the run and starts again with the rules of now, and with the same seed unless another one is given.

## The level

A flow works on a copy of the level that is made at the start, on threads of its own, so the window stays smooth. What it does is shown in the level about twelve times a second, a few milliseconds per frame. These intermediate states are in nobody's undo list. When the run ends they are taken back, and the result is made in the same moment as **one undo step** of whoever started the flow. New blocks are in a group with the name of the flow.

- A flow does not see what people build while it plays.
- What somebody else changes meanwhile stays as they leave it, and a note in the status names it. In a shared level this includes what somebody holds.
- A flow can do no more than whoever started it. Boxes get no commands, files, network or modules from Fluint. A box in C# comes in through the approval for modules only, and like every module it is a program and not in a cage.
- Saving while a flow plays saves what is shown.

### Several at once

Any number of flows and [scripts](scripts.md) can play on one level, also the same one twice. Each has a name: that of its file, `life`, and `life 2` for the next one, or what `--name` says.

```
flow-start life                 "life"
flow-start life --seed 5        "life 2"
flow-pause --name "life 2"      only that one
flow-play --all                 all of them, in one go
flow-status                     all of them
```

Without a name a command means the only one that plays. If there are several, it says which ones, and does nothing.

- **They live in the same world.** What one makes, the others can see and change. A moment is a point on the clock. All that do something at that point first calculate, from how everything was before, and then what they want is carried out in the order in which they were started. So if two of them paint the same block, the later one counts, every time. One that is started again keeps its place.
- **They share the clock.** When the computer is too slow, all of them get slower alike. Flows with speed 0, which are as fast as possible, have a clock of their own.
- **Each is its own undo step.** When one is stopped, the level gets what that one did, and the others go on.
- **Taking one back leaves the others alone.** `flow-stop --undo` takes away only what that one did. If another one has changed the same block, that change stays, and what was covered shows again. Two cases follow from this. What was made by a flow that is taken back goes away with it, also if another one has painted it. And a change that was already covered by a later one that is kept does not come back.
- **What people change** stays as they left it. The flows that play go on with it as soon as the next one is started.
- **A mistake in one** ends only that one. A box that hangs holds up all of them until the limit for a tick is reached, and then the others go on.

## Writing a box in C#

Every class that implements `IFlowNode` is found by the module scan. The built-in boxes are in the module `Fluint.Flows.Boxes` and have no other rights.

```csharp
[FlowNode("nothing-above", "Tells blocks that have something on top from those that have not.")]
[Reach(1)]
[In<Block>("in", "The blocks.")]
[Out<Block>("yes", "Nothing is on top of these.")]
[Out<Block>("rest", "All others.")]
public sealed class NothingAbove : IFlowNode
{
    public void Run(IFlow flow)
    {
        foreach (var block in flow.Read<Block>("in"))
        {
            flow.Send(block.Above.IsEmpty ? "yes" : "rest", block);
        }
    }
}
```

The rules:

1. **Change things only through ports** and through `flow.Change`, which needs `[ChangesLevel]`. It happens when all boxes of the tick are done.
2. **Keep nothing in fields.** One object serves every flow and every core. What has to be remembered belongs into the grid, into a property of an object, or into a wire that leads through `wait`.
3. **Chance is `flow.Random(thing.Id)`**, time is `flow.Time`. `Random`, `DateTime` and `Guid.NewGuid` give something else every time.
4. **Say how far it looks.** `[Reach(1)]` is one metre, or one cell for a box that gets cells, and 0 is only the thing itself. Such a box is called for a part of the things at a time, on several cores at once, so it must not count or compare *across* what arrives. A box that has to, leaves `[Reach]` out and gets everything in one call on one core. Looking further than it says ends the run.
5. **Settings** are a class with a `[Value]` on each property ([what it can say](materials.md)), given to `FlowNode<TSettings>`. `ChoicesFrom = "layer"` makes a text the name of a layer of the grid, which is checked before the flow starts.
6. A box that calculates for long in one call without reading or sending looks at `flow.Stopping`.

Every loop over `flow.Read<Cell>` is fine for a million cells. A box that only passes on or calculates can be faster with whole ranges: `flow.Output("out").SendAll(flow.Input("in"))` gives the values as a `Span<double>`.

**Replacing a box while a flow runs.** The run waits between two ticks, lets go of the old module and goes on with the new one. If a port or setting it needs is gone, it stays paused and says so, until the flow or the module fits again. When the engine itself is replaced, runs end and keep what they have made.

## Limits

A person changes them in the settings of `Flows`. A run that reaches one ends with the name of the box, and the level is as before, or keeps what was made with `flow-start --keep_on_error`.

| | |
|---|---|
| things through a box in one tick | 20 million |
| things that wait | 2 million |
| objects that a flow has made | 10 000 |
| cells, all layers together | 64 million |
| time for one tick | 10 seconds |
| boxes in boxes | 16 deep, 5000 in all, never inside of themselves |

`flow-stop` works in the middle of a tick. .NET cannot end a thread from outside, so a C# box that hangs and never looks up is left behind: the run ends and the level is fine, but that box uses a core until Fluint is closed. A note says so.

## Parts

| Contract in `Fluint.Layer.Playing` | Does |
|---|---|
| `IFlowNode` | a box |
| `IFlowRunner` | checks, starts, changes and stops flows, and says how they are doing |
| `IGrowthCalculator` | works a flow out at once and without a level, for [living things](living-things.md) |
| `IFlowFormat` | reads and writes `.flow` files |
| `ICellGridFactory`, `ICellGridStore` | the cells |
| `ICoreScheduler` | shares work between cores |
| `IFlowEditor` | changes flows step by step, with undo; see [The flow panel](flow-panel.md) |

`RunStatus.Wires` has how many things went through every wire and a value to look at, and `IFlowRunner.Look` a small picture of a layer while the flow plays.
