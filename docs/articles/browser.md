# Fluint in a browser

Fluint can be a page. For now that page shows one block that turns, lit and with a shadow. But everything behind it is Fluint itself and
not a demo beside it: the modules are found in a folder, wired by the container and get a window, the block is made with an operation of the
level editor, and the renderer of the map editor draws it, with its own shaders.

![A block of bricks in a page](images/browser/block.png)

Nothing is published. The page runs on your computer, and only there.

## Try it

A page needs the `wasm-tools` part of .NET, which the program for the desktop does not. It belongs into a copy of .NET, so that nothing
else changes:

```bash
cp -R ~/.dotnet ~/.dotnet-browser
DOTNET_ROOT=~/.dotnet-browser ~/.dotnet-browser/dotnet workload install wasm-tools

browser/run.sh            # http://127.0.0.1:47400
browser/run.sh --aot      # takes minutes to build, and runs faster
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

## When something ends the page without a clear message

- **`aot-runtime-wasm.c`** or `cookie`: .NET calls a native function with a shape that it did not know when the program was built. Add one to
  `WebGLShapes`. If the shape is there, delete `obj` of the program: the SDK does not always notice a new one.
- **`function signature mismatch`**: a declaration in C# and the C function do not agree. Two reasons so far. C functions that take any number of
  arguments, such as `ImGui.Text` and `ImGui.SetTooltip`, cannot be called. And a pointer has 32 bits here, so Dear ImGui has to be
  built with `#define ImTextureID void*`.
- **`PlatformNotSupportedException`**: something starts a thread or waits.
