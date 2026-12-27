# Scripts

A script is a material that is drawn: boxes joined by wires. It says what a surface looks like at every point: its colour, how rough it is, how far it sticks out. [A script as a material](materials.md#a-script-as-a-material) says how to use one. This article is about the language.

**Coloured wires are values.** A box works something out, whenever somebody needs its result. **White wires are order**, for the few boxes in which one thing comes after another, such as `repeat` in a function.

A person draws scripts in the [script panel](script-panel.md), and every change shows at once on what is made of it.

```
script-boxes                         what a script can be built of
file-write materials/rust.script ...
script-check rust                    what is wrong with it
script-show rust                     its lines, and what can be undone
script-edit ...                      changes it box by box
```

## An example

Moss on everything that faces up:

```json
{"fluint_script":1,"about":"Stone with moss on what faces up."}
{"variable":"Moss","type":"color","default":"#5d7a3c","setting":true}
{"name":"color","box":"mix","set":{"a":"#8b8378"},"from":{"b":"moss","by":"is moss"}}
{"name":"is moss","box":"limit","set":{"least":0,"most":1},"from":{"value":"way.up"}}
{"name":"moss","box":"get:Moss"}
{"name":"point","box":"point"}
{"name":"surface","box":"surface","set":{"roughness":0.9},"from":{"color":"color"}}
{"name":"way","box":"parts-of-place","from":{"place":"point.facing"}}
```

`samples/materials/materials` has more: rust, boards, moss and moving water.

## The file

`materials/<name>.script` is text, one JSON object in each line, in a fixed order, so that Git shows what was changed. The first line is about the script, then come variables, functions, and boxes.

| First line | |
|---|---|
| `fluint_script` | the version of the form |
| `about` | what it is |

| Variable | |
|---|---|
| `variable`, `type` | the name, and one of the [types](#types) |
| `per` | nothing for one value for the whole script; `run` for one that every run of a function has for itself |
| `default` | what it starts with |
| `setting` | whether each material can set it, with `min`, `max` and `about` |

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
| `from` | wires into inputs: the name of a box, and its output if it has more than one: `"way.up"` |
| `then` | the white wire to the next box, or for a box with several, `{"yes":"light","no":"dark"}` |
| `at` | its place in the drawing |

An input that has neither `set` nor `from` has its default. **Every setting of a box is an input**, so everything can be typed or come from a wire.

| `box` | |
|---|---|
| `point`, `surface` | where it is asked, and what it looks like there: [the two ends](materials.md#a-script-as-a-material) of every material |
| `times`, `mix`, `noise`, ... | an operation of the language, see `script-boxes` |
| `get:Moss`, `set:Sum`, `increase:Sum` | read a variable, set it, or add to it |
| `call:Stripes` | a function of this script |
| `materials/patterns.script:Bricks` | a function of another script. It has only what its inputs bring: it cannot use the variables of its script |
| `function`, `return` | inside of a function: where it begins, with an output for everything that it takes, and what it gives back |

A script without a surface is a place for functions that others use.

## Types

| `type` | |
|---|---|
| `truth` | yes or no |
| `number` | any number |
| `whole` | a whole number. It fits wherever a number does; the other way round it is rounded |
| `text` | |
| `color` | `"#a9774a"` |
| `place` | `[east, up, south]`, in metres |

`ScriptTypes` in `Fluint.Layer.Scripts` has all of them, with their colours. It is the only place that has.

## From the file to the computer

```
.script ──IScriptFormat──▶ ScriptDocument ──IScriptChecker──▶ CheckedScript ─┬─▶ a shader (IScriptShaders)
           (text)            (as written)     (types, names)     (the contract)    └─▶ .NET code (IScriptSurfaces)
```

**`CheckedScript` is the contract for everybody who turns a script into something that runs.** Every name in it is found, every input has a type and either a value or a wire, every conversion is written down, and there is no mistake left in it.

Maths, comparing, choosing, mixing, colours and noise are **operations** (`ScriptOperations`): the language knows them, and each compiler makes its own code for them.

`Fluint.Scripts.Shaders` writes the shader that the views draw with. `IScriptSurfaces` calculates the same surface in .NET, for pictures and exports without a graphics card. Both give the same numbers, noise included: `tests/Fluint.Editor.Map.Speed -- Metal --surfaces` compares them on a real card, for every operation and all samples.

## Parts

| Contract in `Fluint.Layer.Scripts` | Does |
|---|---|
| `IScriptFormat` | reads and writes `.script` files |
| `IScriptChecker` | finds mistakes, and makes a `CheckedScript` |
| `IProjectScripts` | the scripts of the open project, checked |
| `IScriptEditor` | changes scripts step by step, with undo; see [The script panel](script-panel.md) |
| `IScriptShaders` | turns a surface into code for graphics cards |
| `IScriptSurfaces` | calculates a surface in .NET |

`IMaterialScripts`, in `Fluint.Layer.Levels.Materials`, puts them together for the views, pictures and exports.

What people will see most is in few places on purpose: the words of the file in `ScriptFormat`, names and colours of types in `ScriptTypes`, and names and descriptions of the operations in `ScriptOperations`.
