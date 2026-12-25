# Fluint in a browser

Fluint can be a page. For now that page shows one block that turns, lit and with a shadow. But everything behind it is Fluint itself and
not a demo beside it: the modules are found in a folder, wired by the container and get a window, the block is made with an operation of the
level editor, and the renderer of the map editor draws it, with its own shaders.

![A block of bricks in a page](images/browser/block.png)

Every [look](view-looks.md) works there: <http://127.0.0.1:47400/?look=sketch>.

Nothing is published. The page runs on your computer, and only there.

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
| `Fluint.Windowing.Browser` | a module: the canvas as a window. No keys, mouse or panels yet |
| `Fluint.Graphics.API.WebGL` | a module: the WebGL2 backend |
| `Fluint.Browser.Smoke` | the [checks of the backends](https://github.com/Rainboi64/Fluint/tree/master/tests/Fluint.Graphics.Backend.Smoke), on the graphics card of a page |
| `Fluint.Browser.Facts` | tries what a page can do: threads, modules from bytes, Roslyn, BepuPhysics, Dear ImGui. `Desktop` is the same for the desktop, to compare times |
| `look.mjs` | looks at a page with a Chrome of its own, without a window: pictures, films, the console |

## How it works

**The loop belongs to the page.** On the desktop `IWindowProvider.Start` returns when the window was closed. In a page it returns at once, and
the page calls for every frame. Nothing may wait: while .NET waits, the page stands still.

**Files.** A page has no files at first. `files.zip` holds the DLLs of the modules, the shaders and the project. The program unpacks it into
memory, and from then on Fluint reads files as always. The modules are there twice: their code is part of the program, because only there it
can be compiled ahead and call native functions, and the DLL in the archive is what the scan for modules reads.

**Modules** that come with the page are loaded like on the desktop, only not into a room of their own. .NET cannot unload anything in a page.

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
constant buffers of one pipeline need different names. A test checks that.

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
| Until the first picture | 0.7 to 1.0 s | 0.9 to 1.0 s | |
| Work for one frame of the block | 1.6 to 2.7 ms | 1.4 ms | |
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
