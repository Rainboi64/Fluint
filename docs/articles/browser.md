# Fluint in a browser

Fluint can be a page. It is the whole editor: the same panels, tools, wheel and looks as on the desktop. One draws a block, pulls
its edges, paints it and undoes it all.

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

Fingers look. One finger turns the view. Two fingers move and zoom. On foot there are four keys on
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
| `Fluint.Windowing.Browser` | a module: the canvas as a window, mouse, keys and fingers, and work in slices |
| `Fluint.Projects` | a module: the panel with the projects, and their commands |
| `cimgui` | Dear ImGui as source, unchanged, in the version that the desktop has compiled. Only the page builds it |
| `Fluint.Graphics.API.WebGL` | a module: the WebGL2 backend |
| `Fluint.Browser.Smoke` | the [checks of the backends](https://github.com/Rainboi64/Fluint/tree/master/tests/Fluint.Graphics.Backend.Smoke), on the graphics card of a page |
| `Fluint.Browser.Facts` | tries what a page can do: threads, modules from bytes, Roslyn, Dear ImGui. `Desktop` is the same for the desktop, to compare times |
| `Modules.props` | which modules the page has |
| `site`, `site.py` | the front page, and the command that puts the web site together. See [below](#on-the-web) |
| `card.mjs` | the picture that LinkedIn and others show for the site |
| `weigh.py`, `forget.py` | how much a page loads, for the number while it does; and paths out of a script |
| `pack.py` | packs everything in `samples` for the page, each as a project in a `.zip` file |
| `look.mjs` | looks at a page with a Chrome of its own, without a window: pictures, films, the console, and hands for mouse, keys and fingers |
| `try.mjs` | tries the editor with those hands: files, the clipboard, closing and coming back, a material that is a script, sharp screens, fingers |
| `film.mjs` | makes films of the editor in the page, picture by picture, with the keys and the mouse drawn on them. What it does is in a file with shots, see the top of `film.mjs`. It needs ffmpeg |
| `projects.mjs`, `folder.mjs` | try projects: closing in the middle, two tabs, a full store, a zip and back, and a folder that another program changes |
| `steps.txt`, `steps.py` | what somebody does in the editor. `try.mjs` plays it in the page and `steps.py` on the desktop, and the levels have to be the same |

The parts that are usual .NET have tests in `tests/Fluint.Browser.Tests`, which need no workload.

## On the web

One command puts a web site together from a page that is built: the front page at `/`, Fluint at `/try/`, and the documentation of 2022 where it was. It publishes nothing.

```bash
browser/run.sh --build-only                                                    # or with --aot
python3 browser/site.py --page output/browser/interpreted/wwwroot              # into output/site; without --page it takes the page of --aot
python3 browser/serve.py output/site 47400 /                                   # to look at it as GitHub Pages would send it, or /Fluint/ for a folder
```

`--address` says where the site will be, <https://fluint.alhalabi.dev/> if nothing is said. The card that LinkedIn and others show needs it, and the file `CNAME`, which an address at `github.io` does not get. All links within the site are relative, so it works in a folder such as `/Fluint/` too. The
result replaces everything that the branch `gh-pages` has. Do not put it on top: the files of the program have other names in every build, and the old ones would stay. From that branch the command takes
only the documentation of 2022, by name, and nothing of the site that was there before.

**Nothing private.** The command stops, and takes the front page away again, when it finds a home folder, an e-mail address that is not in a licence, a level, material or prefab that is not in `samples/` as git has it, a file of
more than 100 MB, or a library whose licence is missing in `browser/site/third-party.txt`. `run.sh` builds so that no folder of yours is in the program.

**Without a mouse, or without WebGL 2,** the page says so before it loads anything large. It shows the film of the front page and offers to try anyway: see `begin.js`.

The film is made with `film.mjs`. The pictures of the levels are taken in the page too, when their light has finished: that takes a while, and the camera has to stand still.

## How it works

**The loop belongs to the page.** On the desktop `IWindowProvider.Start` returns when the window was closed. In a page it returns at once, and
the page calls for every frame. Nothing may wait: while .NET waits, the page stands still.

**Work beside the picture.** On the desktop other threads read images, work out scripts of materials, cut large prefabs into triangles and search, while the window
goes on drawing. A page has one thread. So all of this goes through one contract, `IBackground` in `Fluint.Layer/Threading`: whoever has much to do gives
it a function that does one small step and says whether there is more.

| | |
|---|---|
| Desktop | `Background` in `Fluint.Jobs.Base`: threads, as before |
| Page | `Slices` in `Fluint.Windowing.Browser`: after every picture, for as long as is left of 13 ms and at least for 3 ms, one step of everything in turn. While the person does nothing it is at least 20 ms, so what they wait for is there sooner. Whoever waits for a result does the work themselves |

The modules do not know which one it is, and the result is the same.

**Modules.** Their code is part of the page, because only there it can be compiled ahead and call native functions. There is no folder with DLLs. The program
finds the names in its own attributes and hands the assemblies to `InstanceManager` with `builtIn`. From then on they are like modules that were found in
the folder, only that they cannot be swapped: .NET cannot unload anything in a page.

**Files.** A page has no files at first. `files.zip` holds the shaders and fonts, and the page loads it beside the program. A sample that the address asks for is loaded at the same time as the program, and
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
small pictures of the Files panel, searching and looking for changes use it. The files of an export are the same to the last bit. The command `level-export` still takes its time in one piece, because a command answers at
once.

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

**Light from wall to wall** in Render is the same as on the desktop, only later, because the page prepares the level with one thread. The workshop has it with the first pictures. A large
level such as the courtyard has it some seconds after its first picture, has a little grey light until then, and is done after about 40 seconds. Turning the view is as smooth as without it.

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
| Sent to the browser, without samples | 6.3 MB | 15.1 MB |
| `world` in the editor, 1600 x 900: first picture | 1.1 s | 1.1 s |
| Work of the processor for one picture, four views | 4.2 ms | 2.8 ms |
| the same with Objects, Details and Files open | 6.3 ms | 3.7 ms |

The middle picture counts, and only the work inside of the page: what the graphics card needs is not in it.

### What the editor cannot do in a page

| | What happens |
|---|---|
| Chat, agents, multiplayer, the work queue | they are not in the page. Asking the agent in the [Commander](commander.md) says that there is none |
| Commands that wait for a picture, such as `map-screenshot` | say why they cannot |
| Old `.fluint` files, which need SQLite | the page says to save them on a computer first |
| Building and swapping modules | not there |
| `level-picture`, and a command that somebody chooses in the Commander | work, but the page stands still until they are done |

`map-screenshot` asks the window for its next picture and waits for it. In a page the next picture comes only after the command has ended. It would need
commands that go on in a later frame, which no other command needs so far.

### How long the page stands still

The longest pauses in milliseconds, on the same computer. "Before" is the page when all of this was still done in one piece:

| | Before, interpreted | Interpreted | Compiled ahead |
|---|---|---|---|
| Opening `sponza`, until the first picture | 2562 | 833 | 361 |
| `sponza` after the first picture, while the rest appears | 1545 | 253 | 59 |
| Dragging a colour in a script | 80 | 29 | 15 |
| The first change of a number in a script | 189 | 44 | 45 |

This was measured before there was light from wall to wall. That light is prepared after the first picture, and in the courtyard the page now stands still longer meanwhile, when nobody touches it: interpreted once
for 2.0 to 2.3 s, about 20 s after the start, and several times for 0.2 to 0.6 s. Compiled ahead the longest pause after the first pictures is 0.5 s. When the light has finished, the work for one picture while the view turns is 10 ms
interpreted and 5 ms compiled ahead, at 1600 x 900. The lens chamber has no pause over 0.2 s in either.

What is left in `sponza` is mostly images: a JPEG of 1024 x 1024 pixels is unpacked in one piece, which takes 100 to 200 ms each when interpreted. Opening a level reads each of its files in one piece too.

What still takes long in one piece: `LevelViewRenderer` for `level-picture`, and ground, of which every changed tile is calculated before the next picture.

### The first start

Without a wait for the network the first picture is there after 0.8 s interpreted, and an empty level 0.15 s after somebody asks for it. Compiled ahead it is about 1 s. With 20 Mbit/s and 40 ms to the server it is 4.0 s interpreted (7.8 MB) and 9.9 s compiled ahead (22.2 MB), and nearly all
of that is loading. So what makes the first start shorter is to send less. The largest parts are .NET itself (1.4 MB), `Fluint.Layer` and the editor (0.9 MB), and
0.5 MB of XML and databases that the page hardly needs.

### Other things that were tried

Roslyn, the first small module and then each one more:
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
- **CoreCLR** instead of Mono (`UseMonoRuntime=false`) is new in .NET 11 and could not build a program with Roslyn in it.
