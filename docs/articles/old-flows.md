# Old flows

Until December 2026 Fluint had two languages: flows (`.flow`), where things ran through filter boxes, and [scripts](scripts.md). Now there are only scripts. Nothing plays or grows a `.flow` any more, but one command makes scripts of them.

```
script-from-flow            all of them in the project
script-from-flow life       only flows/life.flow
```

A double click on the grey `.flow` file in the Files panel does the same, and opens the script.

- **The old file stays** as it is, beside the new one: `flows/life.flow` becomes `scripts/life.script`, or `life-2` when there is another `life` already. Run again, the command leaves the script alone, with all that was changed in it since.
- **Levels open without loss.** What has grown from a flow stays as it was last, and the level says that its flow has to be turned into a script. After that it grows from the script, with its seed, its settings and everything that was changed by hand. In open levels that is one undo step and has to be saved. The others are changed in their files.
- **It says box by box what it could not turn over.** The rest of the script is there, and a mistake in it is written at its box in the [script panel](script-panel.md).

## What cannot be turned over

| In the flow | Instead |
|---|---|
| `count` | it counted all things that came at once, and in a script every one goes its own way. Add to a variable with `increase`, and look at it in the event `after` |
| `combine` | one box can take both wires. Which two, has to be drawn by hand |
| `blocks-to-cells` | `cell-at` finds the cell in which the middle of a block is, but not all that it fills |
| `slice`, and `point` for a place that was typed | the places come from another box, such as `go` |
| a box of your own in C# | a method with `[ScriptBox]`, see [writing a box in C#](scripts.md#writing-a-box-in-c) |
| a choice, such as a side, that came from a setting of the flow | is typed at the box, with what the setting said |

## What is different

- **Chance falls differently.** The same seed gives another tree of the same kind. Without chance every piece is where it was, and has the same name.
- **The first beat is one beat after the start**, and not at the start itself.
- **When two events of the same moment set the same variable of a cell**, the later name in the alphabet counts. In flows the seed decided.
- **`wait` is a message to itself**: `tell` with some seconds, and the event `told`.

## Other names

| Before | Now |
|---|---|
| `flow-start`, `-status`, `-pause`, `-play`, `-step`, `-restart`, `-stop`, `-change` | the same with `script-` |
| `flow-boxes`, `-check`, `-new`, `-open`, `-show`, `-edit`, `-undo`, `-redo` | the same with `script-` |
| `flow-gather` | `gather` in `script-edit` |
| `"flow": "tree"` in `grow`, `paint` and `set_growth` | `"script": "tree"` |
| the setting `tool.brush.flow` | `tool.brush.script` |
| errors `flow_busy`, `flow_ended`, `flow_playing`, `flow_takes`, `no_flow` | `run_busy`, `run_ended`, `run_playing`, `script_takes`, `not_started` |
| the settings file `FlowLimits.json` | `RunLimits.json`. What was changed in the old one is taken over |
| `FLUINT_FLOW_SPEED` | `FLUINT_SPEED` |
| `Fluint.Layer.Flows`, for modules | `Fluint.Layer.Playing` and `Fluint.Layer.Scripts` |

Modules that were built against the old names have to be changed and built again.
