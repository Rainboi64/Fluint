# Fluint in a browser

Fluint can be a page. For now that page is a player: it opens a level with its project, one looks around in it and walks through it, presses
Play, and machines, scripts and loose things run. What moves can be taken with the mouse and thrown. There are no panels and no tools yet, so
nothing of the level can be changed.

![The engine in a page](images/browser/engine.png)

It is Fluint itself and not a demo beside it: the same modules, wired by the container, with a page as their window. The view is the 3D view
of the map editor, with its cameras, its walk mode, its shaders and every [look](view-looks.md): <http://127.0.0.1:47400/?open=engine&look=sketch>.

Nothing is published. The page runs on your computer, and only there.

| In the page | |
|---|---|
| Drag | turns the view. While the level plays, takes what is under the pointer; let go to throw it |
| Right button, wheel, two fingers on a touchpad | as in the 3D view of the editor |
| One finger, two fingers on a screen | turn the view or take something; move and zoom |
| **Walk** | on foot from where the middle of the picture is. The page holds the pointer until `Esc`. Keys as in [the editor](map-editor.md) |
| **Open…**, or drop a file | a `.level` file, or the folder of a project as a `.zip` file. It is unpacked into the memory of the page and sent nowhere |

## Try it

A page needs the `wasm-tools` part of .NET, which the program for the desktop does not. It belongs into a copy of .NET, so that nothing
else changes:

```bash
cp -R ~/.dotnet ~/.dotnet-browser
DOTNET_ROOT=~/.dotnet-browser ~/.dotnet-browser/dotnet workload install wasm-tools

browser/run.sh            # http://127.0.0.1:47400
browser/run.sh --aot      # takes about eight minutes to build. What calculates a lot runs two to four times as fast
```

`build.sh` and `run.sh` know nothing of it. The projects are in `browser`, not in `src` and not in `Fluint.sln`.

| In `browser` | |
|---|---|
| `Fluint.Browser` | the page: what `Fluint.Editor.Runtime` is on the desktop |
| `Fluint.Browser.Desktop` | lets a level run without pictures as the page does, to compare times and places |
| `Fluint.Windowing.Browser` | a module: the canvas as a window, mouse, keys and fingers, and work in slices. No panels yet |
| `Fluint.Graphics.API.WebGL` | a module: the WebGL2 backend |
| `Fluint.Browser.Smoke` | the [checks of the backends](https://github.com/Rainboi64/Fluint/tree/master/tests/Fluint.Graphics.Backend.Smoke), on the graphics card of a page |
| `Fluint.Browser.Facts` | tries what a page can do: threads, modules from bytes, Roslyn, BepuPhysics, Dear ImGui. `Desktop` is the same for the desktop, to compare times |
| `Modules.props` | which modules the page has |
| `pack.py` | packs everything in `samples` for the page, each as a project in a `.zip` file |
| `look.mjs` | looks at a page with a Chrome of its own, without a window: pictures, films, the console, and hands for mouse, keys and fingers |
| `try.mjs` | tries the player with those hands |
| `compare.py` | compares the places of two runs, to the last bit |

The parts that are usual .NET have tests in `tests/Fluint.Browser.Tests`, which need no workload.

## How it works

**The loop belongs to the page.** On the desktop `IWindowProvider.Start` returns when the window was closed. In a page it returns at once, and
the page calls for every frame. Nothing may wait: while .NET waits, the page stands still.

**Work beside the picture.** On the desktop other threads calculate what grows and what images and scripts of materials are, while the window
goes on drawing. A page has one thread. So all of this goes through one contract, `IBackground` in `Fluint.Layer/Threading`: whoever has much to do gives
it a function that does one small step and says whether there is more.

| | |
|---|---|
| Desktop | `Background` in `Fluint.Jobs.Base`: threads, as before |
| Page | `Slices` in `Fluint.Windowing.Browser`: after every picture, for as long as is left of 13 ms and at least for 3 ms, one step of everything in turn. Whoever waits for a result does the work themselves |

The modules do not know which one it is, and the result is the same. `ILevelRunner` never had threads: a level runs for at most 8 ms per picture, on the desktop too. When a step takes longer than
its time, the level goes slower and does the same.

**Modules.** Their code is part of the page, because only there it can be compiled ahead and call native functions. There is no folder with DLLs. The program
finds the names in its own attributes and hands the assemblies to `InstanceManager` with `builtIn`. From then on they are like modules that were found in
the folder, only that they cannot be swapped: .NET cannot unload anything in a page.

**Files.** A page has no files at first. `files.zip` holds the shaders. The sample that is asked for is loaded at the same time as the program, and
the others when somebody chooses them. All are unpacked into memory, and from then on Fluint reads files as always.

**Input.** A page hears at once what happens, and Fluint asks once per picture. `window.js` collects what the page hears, and `PageEvents` deals it out picture by picture. When a
key goes down and up between two pictures, the second waits for the next one, so nothing is missed on a slow computer.

**A level to look at.** `ILevelVisit` is the 3D view of the editor for whoever has no editor around it. `LevelVisit` implements it in `Fluint.Editor.Map`, with the same controller,
renderer and overlays. Between it and the mouse is `VisitInput`: it turns the view where the left button would select something, and does not hear keys that change the level.

**OpenGL.** WebGL2 is close to OpenGL 3.3, so the backend is `GLCommon` with a few calls replaced. OpenTK's class with the functions cannot start
in a page. So `GLCommon` has a class `GL` of its own with the ninety functions Fluint uses, looked up by name. The desktop uses the same one.

| Missing in WebGL2 | Instead |
|---|---|
| buffer textures, for `IStructuredBuffer` | an image with 2048 entries in a row |
| `glDrawElementsBaseVertex` | the attributes are read from further on |
| `glGetTexImage` | a framebuffer around the texture |
| `glPolygonMode`, depth clamp | extensions, where the browser has them |
| a border colour around images | nothing. Fluint does not use it |
| a buffer that holds both vertices and indices in its life | each has a call of its own |

**Shaders** are the same text as everywhere, with other definitions in front: see `ShaderText` and `WebGLDevice`. They are compiled by the browser.
There is nothing to translate beforehand, because only Metal and Vulkan need Shaderc and SPIRV-Cross. One rule is stricter: values in different
constant buffers of one pipeline need different names, and an image has to be called something else than they. A test checks that.

**Errors** of OpenGL are not asked for after every pass, because the page waits for another process each time. The browser writes them into its
console. `FLUINT_GL_VALIDATE=1` asks after every command, as on the desktop.

## When something ends the page without a clear message

- **`aot-runtime-wasm.c`** or `cookie`: .NET calls a native function with a shape that it did not know when the program was built. Add one to
  `WebGLShapes`. If the shape is there, delete `obj` of the program: the SDK does not always notice a new one.
- **`function signature mismatch`**: a declaration in C# and the C function do not agree. Two reasons so far. C functions that take any number of
  arguments, such as `ImGui.Text` and `ImGui.SetTooltip`, cannot be called. And a pointer has 32 bits here, so Dear ImGui has to be
  built with `#define ImTextureID void*`.
- **`PlatformNotSupportedException`**: something starts a thread or waits.

## What a page can do

Measured on an Apple M4 with Chrome and .NET 11.0.1, on the same computer that serves the page.

| | Interpreted | Compiled ahead | Desktop |
|---|---|---|---|
| Sent to the browser | 7.0 MB | 16 MB | |
| Until the first picture | 1.2 s | 1.5 s | |
| Work for one frame of the block | 3 ms | 1.8 ms | |
| BepuPhysics, one step with 1000 boxes that touch | 29 to 33 ms | 14 ms, without SIMD | 0.66 ms, one thread |
| Roslyn, first small module, then each one more | 480 ms, 65 to 100 ms | 400 ms, 15 to 21 ms | 1000 to 2000 ms, 46 to 82 ms |

- **Threads.** Without more work there are none. `Task.Run` works, but on the one thread there is, so the page stands still meanwhile. `new Thread` and
  everything that waits throws a `PlatformNotSupportedException`: `Task.Wait`, `Monitor.Wait`, `SemaphoreSlim.Wait`. A build with `WasmEnableThreads`, which is
  experimental and needs the `wasm-experimental` workload, has all of it. The page has to be sent with the headers `Cross-Origin-Opener-Policy: same-origin` and
  `Cross-Origin-Embedder-Policy: require-corp`, as `serve.py` does. And it has to prepare enough threads (`pthreadPoolInitialSize`), or
  `Parallel.For` waits for ever. The block does not draw there yet: .NET then runs on a thread beside the page. WebGL starts when its calls are
  sent over, but the page may not call .NET for a frame and wait for it.
- **Modules from bytes** load and run. They are interpreted, and never go away again.
- **Roslyn** runs. It needs reference DLLs to compile against, which the page has to bring.
- **Dear ImGui** runs, and Fluint's own renderer for it draws it in the page.
- **BepuPhysics** runs. .NET's compiler for pages crashes on it unless SIMD is switched off for the whole program (`WasmEnableSIMD=false`).
- **CoreCLR** instead of Mono (`UseMonoRuntime=false`) is new in .NET 11 and could not build a program with Roslyn in it.
