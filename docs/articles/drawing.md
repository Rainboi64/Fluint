# How the views draw a level

A view shows a level with a million pieces. This page says how, for whoever adds something that is drawn.

Blocks made by hand are collected in chunks of 64 (`LevelGeometry`). Copies of prefabs and living things can be very many and are often alike, so they go another way:

| In `Fluint.Editor.Map` | |
|---|---|
| `SceneShape` | what is in a prefab or has grown: boxes as a place, a turn and a size; everything else as triangles and lines. All things that look the same have the same object |
| `ShapeStore` | the shapes on the graphics card, each once, in pages of 1 MB |
| `ThingBatch` | the things: per thing a shape, a place and colours. To move one, only these numbers are sent |
| `ViewCut` | what a view sees |

A shape is cut into **blocks** of 16 boxes or 32 triangles. For every picture a list of the blocks that the view sees is made, and `ICommandList.DrawInstanced` draws one list per page. The vertex shader reads block, thing and box from structured buffers and works out the corners. So the number of draw calls hardly depends on how many things or different shapes there are.

Only the three sides of a box that look towards the viewer are sent. Lines that are too short and too far away to be seen are not sent either.

What a selection adds, a tint, an outline or a lit piece, is drawn from the same shapes with the same shader. It has to be: only then it lands on exactly the same depth.

## Looks

What a view shows of all this is up to its [look](view-looks.md), which can come from any module. `ViewFrame` writes down the passes that a look asks for, `LookPipelines` compiles their shaders, each once, and `MapRenderer.Record` carries them out: with the same blocks, the same culling and the same draw calls for every look. Then it draws the selection on top.

Faces are drawn in two ways. Render sorts them by image. A [material that is a script](materials.md#a-script-as-a-material) is sorted like one with an image of a metre by a metre, so it has the same blocks, culling and draw calls; only its pixel shader is another one (`LookPipelines.Of` with a `ScriptShader`), compiled beside the window and shared by all materials with the same script. A look with a shader of its own gets all of them at once, with the number of the block in every corner.

## Rules

- A thing or a kind of thing is never known here. Whatever `document.ContentOf` answers is drawn.
- Clicks and rectangles use the same blocks (`ScenePicker`). They give the same answer as if every corner was looked at; `ThingTests` compares both.
- `SceneObject.Points`, `Edges` and `Faces` still give every corner, but are only worked out when somebody asks. Do not ask for them on every frame.

## Where more would fit

None of this exists yet.

- **Far things as a few large boxes** in their average colours: a second, small list of boxes in `SceneShape`, chosen in `ThingBatch.Look` where faded lines are left out now.
- **Smooth surfaces as pieces**: one more list in `SceneShape`, with its own page set and vertex shader, next to boxes and triangles.

## Measuring

`tests/Fluint.Editor.Map.Speed` times the views for a level of any size and compares pictures before and after a change. Its README says how.
