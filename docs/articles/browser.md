# Fluint in a browser

Fluint can be a page. It is the whole editor: the same panels, tools, wheel and looks as on the desktop. One draws a block, puts a motor on
a wheel, presses Play and undoes it all.

![The editor in a page](images/browser/editor.png)

It is Fluint itself and not a demo beside it: the same modules, wired by the container, with a page as their window. So this article only says what is
different. Everything else is as in the other articles.

Nothing is published. The page runs on your computer, and only there.

| In the page | |
|---|---|
| **File → Open from this computer…**, or drop a file | a `.level` file, or the folder of a project as a `.zip` file. It is unpacked into the memory of the page and sent nowhere |
| **File → Samples** | the projects in `samples`. <http://127.0.0.1:47400/?open=garden> begins with one of them, without the [start screen](start-screen.md) |
| **File → Download** | the level as it is now, as a file for your computer. **Export** gives its files in the same way |
| **Save** | writes into the project in the page, not onto your computer |

### Projects

**What you do is still there when you close the tab.** A second and a half after you have changed something, and when you close the tab, the browser keeps the project, with all open levels and what is
not saved in them. The next time it is the first one on the [start screen](start-screen.md), and Enter goes on with it. The undo steps are not kept. A sample becomes a project of yours with your first change, called like its card.

**File → Projects…** shows them all, with a picture and when each was changed.

![Projects in a page](images/browser/projects.png)

| | |
|---|---|
| **New**, or a double-click on another one | the one before is kept first. When that is not possible, it stays open and the page says why |
| right-click | open, rename, copy, delete. Deleting asks first, because there is no way back |
| **Open a file…** | a `.zip` or a `.level` becomes a project beside the others, and never takes the place of one |
| **Download** | the project as a `.zip`, with everything as it is now. Unpack it, and the program on a computer opens the folder with `--project`. A `.zip` of such a folder opens here in the same way |
| **Open a folder…** | only in browsers that can do it, such as Chrome and Edge. The page works on a folder of your computer, and Fluint there can work on the same one |

An agent has the same with `projects`, `project-new`, `project-open`, `project-rename`, `project-copy`, `project-delete` and `project-download`.

**In two tabs** only one can have a project open. The other says so, and can open a copy. If two have changed the same project after all, in a browser that cannot prevent it, the second is kept as
a project of its own.

**A folder of your computer** gets a file when you save it, not before. What is not saved stays in the browser. Every two seconds the page looks for what other programs have changed there. When both have
changed the same file, theirs stays and yours goes beside it as `name (from the browser)`. A level that another program has changed is not written over, as on the desktop. After closing the tab the browser may ask you again
whether the page may use the folder. Names that begin with a dot, such as `.git`, are not touched.

**How much room there is** the panel says, as far as the browser knows it. Do not rely on the number: Chrome always claims to have a few GB more, even on a full disk. When something really does not fit,
the page says that it is not kept, tries again every half a minute, and does not leave the project until it is kept or you have downloaded it.

**A browser may throw away what it keeps** when the computer runs out of room, or after some weeks without a visit. The page asks it not to, and says in the panel when the browser has not agreed. It is also gone when you
delete the data of the page. So download what matters to you.

### Keys that belong to the browser

A page never hears some keys, and others do something in the browser that people rely on. These stay with the browser:

| Keys | In the browser | In Fluint instead |
|---|---|---|
| Cmd or Ctrl+`N` | a new window | Alt+`N` for a new level. The menu shows it too |
| Cmd or Ctrl+`W`, `T`, `Tab` | close, open and change tabs | Fluint does not use them |
| Cmd or Ctrl+`R`, `L`, `Q`, `H`, `M`, `+`, `-` | load again, the address, end, hide, smaller, zoom | Fluint does not use them |

Tab alone stays in the page and begins [Edit mode](edit-mode.md).

[Copy and paste](copy.md) work with the clipboard of the computer, for objects and for text. A page only learns what is on it when you press the keys for it.
So **Paste** in the menu brings what was copied in this page last.

### On a screen for fingers

Fingers look and play. One finger turns the view, or takes something that moves while the level plays. Two fingers move and zoom. On foot there are four keys on
the screen. For drawing and moving, use a mouse or a touchpad.

## Try it

A page needs the `wasm-tools` part of .NET, which the program for the desktop does not. It belongs into a copy of .NET, so that nothing
else changes:

```bash
cp -R ~/.dotnet ~/.dotnet-browser
DOTNET_ROOT=~/.dotnet-browser ~/.dotnet-browser/dotnet workload install wasm-tools

browser/run.sh            # http://127.0.0.1:47400
browser/run.sh --again    # after a change of C# or of the page: quicker
browser/run.sh --aot      # takes about eleven minutes to build. What calculates a lot runs two to seven times as fast
```

`build.sh` and `run.sh` know nothing of it. The projects are in `browser`, not in `src` and not in `Fluint.sln`.

| In `browser` | |
|---|---|
| `Fluint.Browser` | the page: what `Fluint.Editor.Runtime` is on the desktop |
| `Fluint.Browser.Desktop` | lets a level run without pictures as the page does, to compare times and places |
| `Fluint.Windowing.Browser` | a module: the canvas as a window, mouse, keys and fingers, and work in slices |
| `Fluint.Projects` | a module: the panel with the projects, and their commands |
| `cimgui` | Dear ImGui as source, unchanged, in the version that the desktop has compiled. Only the page builds it |
| `Fluint.Graphics.API.WebGL` | a module: the WebGL2 backend |
| `Fluint.Browser.Smoke` | the [checks of the backends](https://github.com/Rainboi64/Fluint/tree/master/tests/Fluint.Graphics.Backend.Smoke), on the graphics card of a page |
| `Fluint.Browser.Facts` | tries what a page can do: threads, modules from bytes, Roslyn, BepuPhysics, Dear ImGui. `Desktop` is the same for the desktop, to compare times |
| `Modules.props` | which modules the page has |
| `pack.py` | packs everything in `samples` for the page, each as a project in a `.zip` file |
| `look.mjs` | looks at a page with a Chrome of its own, without a window: pictures, films, the console, and hands for mouse, keys and fingers |
| `try.mjs` | tries the editor with those hands: files, the clipboard, closing and coming back, sharp screens, fingers |
| `projects.mjs`, `folder.mjs` | try projects: closing in the middle, two tabs, a full store, a zip and back, and a folder that another program changes |
| `steps.txt`, `steps.py` | what somebody does in the editor. `try.mjs` plays it in the page and `steps.py` on the desktop, and the levels have to be the same |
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

**Files.** A page has no files at first. `files.zip` holds the shaders. A sample that the address asks for is loaded at the same time as the program, and
the others when somebody chooses them. The start screen loads only their pictures, after the first picture of the page. All are unpacked into memory, and from then on Fluint reads files as always.

**Input.** A page hears at once what happens, and Fluint asks once per picture. `window.js` collects what the page hears, and `PageEvents` deals it out picture by picture. When a
key goes down and up between two pictures, the second waits for the next one, so nothing is missed on a slow computer.

**Fingers.** A finger is too thick to edit with. So between it and the editor is `VisitInput`: one finger turns the view where the left button would select something, and keys that
change the level are not heard.

**Letters.** Some letters take several keys, such as ´ and e. While somebody types, a field that nobody sees has the keyboard, and the browser puts the letter together in it.

**Files from outside.** The modules do not know that there is a page. A host that keeps the files of a project to itself registers `IOutsideFiles`. Then the menu has the entries for opening from the
computer, samples and downloads. On the desktop nobody registers it, and nothing of it is seen.

**Projects.** `IProjectShelf` in `Fluint.Layer` is the list and what can be done with it, apart from any panel. The page registers `Shelf`; on the desktop there is none. `Keeper` notices what has changed and sends only those files, and the
levels that are not saved as `.kept/…`. `store.js` writes them into IndexedDB in one transaction, so there is all of a save or nothing. Each save says which version it follows, and a lock of the
browser (`navigator.locks`) belongs to the tab that has the project open. A project in the memory of the page is a folder as on the desktop, and all of Fluint reads files as always.

**Slow work with files** goes in small steps too, on the desktop and here: `Steps<T>` in `Fluint.Layer/Threading` is work that stops now and then to let others go on. An export, the
small pictures of the Files panel, searching and looking for changes use it. The files of an export are the same to the last bit. Two things still take their time in one piece: the command `level-export`, because a command answers at
once, and `machine-check` for bodies that are inside of each other.

**When Fluint stops because of a mistake in it,** the page says so. What was kept until then is there after loading it again.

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
  arguments, such as `ImGui.Text` and `ImGui.SetTooltip`, cannot be called; `PanelDrawing` has other ones, and a test finds new calls. And a pointer has 32 bits here, so Dear ImGui has to be
  built with `#define ImTextureID void*`.
- **`PlatformNotSupportedException`**: something starts a thread or waits.

## What a page can do

Measured on an Apple M4 with Chrome and .NET 11.0.1, on the same computer that serves the page.

| | Interpreted | Compiled ahead |
|---|---|---|
| Sent to the browser, without samples | 7.9 MB | 19.9 MB |
| `world` in the editor, 1600 x 900: first picture | 2.5 s | 2.4 s |
| Work of the processor for one picture, four views | 6.0 ms | 3.6 ms |
| the same with Objects, Details and Files open | 8.6 ms | 4.6 ms |
| the same while the level plays | 9.7 ms | 5.1 ms |

The middle picture counts, and only the work inside of the page: what the graphics card needs is not in it.

The next table is from the player that the page was before, with one view and without panels. One step of the level, on average over five seconds of its time. There are 120 steps in a second, so it goes at full speed below about 4 ms, when 8 ms of every picture are for the level.

| Sample | Interpreted | Compiled ahead | Desktop | First picture | Pictures, and how fast its time goes |
|---|---|---|---|---|---|
| `engine` | 0.47 ms | 0.09 ms | 0.13 ms | 9.9 s, 4.9 s | 60, 1.00; 60, 1.00 |
| `springs-and-flywheel` | 13.9 ms | 2.1 ms | 0.81 ms | 1.6 s, 1.8 s | 60, 0.50; 60, 1.00 |
| `cart-on-a-hill`, rolls freely | 24.3 ms | 5.6 ms | 3.2 ms | 1.6 s, 1.9 s | 59, 0.58; 60, 0.85 |
| `cart-with-a-motor`, rolls freely | 9.6 ms | 1.9 ms | 1.2 ms | 1.6 s, 1.8 s | 57, 0.53; 60, 0.97 |
| 50 loose boxes | 0.70 ms | 0.30 ms | 0.11 ms | 1.4 s, 1.7 s | 60, 0.97; 60, 1.00 |
| `bricks-and-dominoes`, 135 loose | 9.3 ms | 4.6 ms | 1.4 ms | 2.1 s, 2.0 s | 54, 0.50; 60, 0.72 |
| `drums`, with scripts | 0.95 ms | 0.31 ms | 0.18 ms | 1.5 s, 1.9 s | 60, 1.00; 60, 1.00 |
| `world`, with scripts | 2.4 ms | 1.1 ms | 1.1 ms | 1.5 s, 2.1 s | 40, 0.92; 59, 0.90 |

The last two columns are interpreted first, then compiled ahead. `engine` opens slowly because its teeth are cut out while it opens.

### Is it the same as on the desktop?

`Fluint.Browser.Desktop` and the page let the same level run without a picture, and `compare.py` compares where everything is after 600 steps.

| | Interpreted | Compiled ahead |
|---|---|---|
| Scripts and what they make (`drums`, `world`) | the same to the last bit | the same to the last bit |
| Machines (`engine`, `springs-and-flywheel`) | all but one part to the last bit, that one within 10⁻¹³ m | as interpreted |
| Machines that roll freely (`cart-on-a-hill`) | the same place within 10⁻⁹ m for three seconds. **Then another result**: the cart meets a stack of crates, and some of them lie many metres away | another result |
| Loose things | the same to the last bit | **another result.** 50 boxes: up to 0.35 m apart. A wall that is knocked over: some bricks lie many metres away |

In machines something small is different from the first quarter of a second on. The likely reason is the sine and the other functions that .NET takes from the system: a page has other
ones, which round the last digit another way. Where many things push each other, it grows until something falls to the other side. This reason is not proven.

Loose things differ because of SIMD, which has to be off when the page is compiled ahead. BepuPhysics adds up in another order then, and what falls over ends elsewhere.
A desktop with `DOTNET_EnableHWIntrinsic=0` has exactly the places of the loose things in that page, to the last bit. The page itself gives the same each time.

### What the editor cannot do in a page

| | What happens |
|---|---|
| Chat, agents, multiplayer, the work queue | they are not in the page. Asking the agent in the [Commander](commander.md) says that there is none |
| A script that runs on its own, not on an object | says that it needs a thread. On objects it runs when the level plays. `IBackground.HasThreads` tells a module which of the two it is |
| Commands that wait for a picture, such as `map-screenshot` | say why they cannot |
| Old `.fluint` files, which need SQLite | the page says to save them on a computer first |
| Building and swapping modules | not there |
| Larger searches, the small pictures of files, shapes of living things, exports | work, but the page stands still for that moment. They use `Task.Run` or `Parallel.For`, for which there is only the one thread |

### Other things that were tried

BepuPhysics alone, one step with 1000 boxes that touch: 29 to 33 ms interpreted, 14 ms compiled ahead without SIMD, 0.66 ms on the desktop with one thread. Roslyn, the first small module and then each one more:
480 ms and 65 to 100 ms interpreted, 400 ms and 15 to 21 ms compiled ahead, 1000 to 2000 ms and 46 to 82 ms on the desktop.

- **Threads.** Without more work there are none. `Task.Run` works, but on the one thread there is, so the page stands still meanwhile. `new Thread` and
  everything that waits throws a `PlatformNotSupportedException`: `Task.Wait`, `Monitor.Wait`, `SemaphoreSlim.Wait`. A build with `WasmEnableThreads`, which is
  experimental and needs the `wasm-experimental` workload, has all of it. The page has to be sent with the headers `Cross-Origin-Opener-Policy: same-origin` and
  `Cross-Origin-Embedder-Policy: require-corp`, as `serve.py` does. And it has to prepare enough threads (`pthreadPoolInitialSize`), or
  `Parallel.For` waits for ever. Drawing does not work there yet: .NET then runs on a thread beside the page. WebGL starts when its calls are
  sent over, but the page may not call .NET for a frame and wait for it.
- **Modules from bytes** load and run. They are interpreted, and never go away again.
- **Roslyn** runs. It needs reference DLLs to compile against, which the page has to bring.
- **Dear ImGui** runs, and Fluint's own renderer for it draws it in the page.
- **BepuPhysics** runs. .NET's compiler for pages crashes on it unless SIMD is switched off for the whole program (`WasmEnableSIMD=false`). So it is off when compiled ahead, and on when interpreted.
- **CoreCLR** instead of Mono (`UseMonoRuntime=false`) is new in .NET 11 and could not build a program with Roslyn in it.
