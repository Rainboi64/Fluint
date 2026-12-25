# Old flows

Until December 2026 Fluint had two languages: flows (`.flow`), where things ran through filter boxes, and [scripts](scripts.md). Now there are only scripts. This page is the list of what happens to the old ones.

## What moves

| Old flow | Becomes |
|---|---|
| `tree`, `snowflake`, `ivy`, `stones`, `fence` | scripts that grow [living things](living-things.md) |
| `ants` | a script on a level |
| `life` | `life.script`, which is there already |
| `.flow` files of people | scripts, with a command. The old file stays beside the new one. What cannot be turned over is said box by box |
| living things in levels that name a `.flow` | the same command changes them. Seed, settings and changes by hand stay |
| the brush, `grow`, `paint`, `set_growth` | take scripts only |

General parts that the language gets for this: a place at every corner of a line, places scattered in an area, looking from one place to another, lying along a surface, objects near another object, an object or a place that goes along with `tell`, and a name for a round of `for-each`, so that a piece keeps its name when the list changes in front of it.

## What stays

What scripts run on: the grid, chance, the stage, the player with its time, pause and undo step, sharing work between cores, several runs at once, limits, and growing in the background. Names that say "flow" there get one that fits.

## What is deleted

- the file format, its boxes (`Fluint.Flows.Boxes`), compiler and simulation (most of `Fluint.Flows.Engine`)
- `Fluint.Flows.Editor`, `Fluint.Flows.Panel`, `Fluint.Flows.Commands` and all `flow-` commands
- their contracts in `Fluint.Layer.Flows`: `IFlowNode`, `IFlow`, `Space`, `IFlowRunner`, `IFlowEditor`, `IFlowFormat`, `FlowDesk`
- `samples/flows`, the articles `flows.md` and `flow-panel.md`, and tests that only test the old system
