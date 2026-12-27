# Fluint [![CodeFactor](https://www.codefactor.io/repository/github/rainboi64/fluint/badge)](https://www.codefactor.io/repository/github/rainboi64/fluint)
[![ForTheBadge built-with-love](http://ForTheBadge.com/images/badges/built-with-love.svg)](https://GitHub.com/Naereen/)
## Build Status
| Platform        | Status                                                                                                                                                                                              |
|-----------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| Ubuntu Desktop  | [![.NET Core Ubuntu Desktop](https://github.com/Rainboi64/Fluint/actions/workflows/dotnet-ubuntu-desktop.yml/badge.svg)](https://github.com/Rainboi64/Fluint/actions/workflows/dotnet-ubuntu-desktop.yml) |
| Windows Desktop | [![.NET Core Windows Desktop](https://github.com/Rainboi64/Fluint/actions/workflows/dotnet-windows-desktop.yml/badge.svg)](https://github.com/Rainboi64/Fluint/actions/workflows/dotnet-windows-desktop.yml) |
| MacOS Desktop   | [![.NET Core MacOS Desktop](https://github.com/Rainboi64/Fluint/actions/workflows/dotnet-macos-desktop.yml/badge.svg)](https://github.com/Rainboi64/Fluint/actions/workflows/dotnet-macos-desktop.yml)    |

## What is Fluint

This project was born out of the frustrations of the cumbersome, non-intuitive, level design process that modern 3D tools provide. our mission with this project is to build a utility that's aimed at making the level design process as efficient and mindless as possible, we want to provide powerful yet fluent tools for the designer.

## The Fluint paradigm
Fluint is created around the philosophy of superflexiblity. at it's core ``Fluint.Layer`` has an interface specification that specifies all the functionality of fluint, in it is also built a math library, some useful helper functions and a dynamic dependency injection container which loads all the classes, and modules at runtime, allowing for the superflexible nature of fluint. in fluint if you can see it, you can mod it.

## Project Status
work on this project is very slow since am doing other stuff. and it's honestly not a top priority.
coding on this is generally for fun. feel free to contirbute.

## Building
Fluint has scripts to automatically build and setup the file structure, mainly fluint has two important build configurations ``Release With Modules Setup`` and ``Debug With Modules Setup`` these two build configuration will automatically copy the modules into the defualt ``(SlnDir)/output/<debug or release>/AnyCPU/base/`` directory.

included is also a shell script for building and running fluint in the output directory.

These two configurations, and so ``./build.sh`` and ``./run.sh``, build everything in ``src`` but not the tests or ``Game``. ``dotnet build`` without a configuration builds the whole solution, tests included, and ``dotnet test tests/<name>`` builds what that test needs. ``dotnet sln add`` puts a new project into every configuration. That is right for a module; for a test project, remove its ``With Modules Setup`` lines that end in ``Build.0`` from ``Fluint.sln``. ``SolutionTests`` in ``tests/Fluint.Layer.Tests`` names them if they were forgotten.

## Running 
`./run.sh` builds Fluint and starts the editor. Nothing has to be copied by hand: native libraries are found inside the modules folder. It opens the map editor.

It starts an optimised program from `output/debug/AnyCPU`. To go through the code step by step with a debugger, start it with `./run.sh --unoptimised`: the same place with the same projects, but several times slower. Modules that are compiled while Fluint runs are optimised when Fluint itself is.

### AI agents
Start Fluint with `--mcp` and point the agent at `tools/fluint-mcp.py`, for example `claude mcp add fluint -- python3 "$PWD/tools/fluint-mcp.py"`. It reads the access token by itself and reconnects when Fluint is restarted.

## Modules

you can access the ``Fluint.Layer`` documentation by clicking [here](.).

Currently these modules include :
* [``Fluint.Configuration.Base``](.) is a module that implements tools for storing, reading, and writing configurations, and the theme, which changes in real-time.
* [``Fluint.Diagnostics.Base``](.) is a module that implements tools for logging, and debugging.
* [``Fluint.Input.Base``](.) is a module that implements mouse, and keyboard input into Fluint.
* [``Fluint.IO.Base``](.) is a module that opens model files with Assimp. Nothing uses it yet; importing models into a level will.
* [``Fluint.Localization.Base``](.) is a module that implements a localization/globalization system into fluint, with expandability in mind.
* [``Fluint.SDK.Base``](.) is a module that provides a toolset to make the debugging and module creation process for developers and third-parties easier.
* [``Fluint.SDK.Commands.Base``](.) is a module that contains the built-in console commands (the ones typed at the ``λ`` prompt).
* [``Fluint.Mcp.Base``](.) is an optional module that offers the commands to AI agents as tools, through a Model Context Protocol server on this computer only. It is off unless started with ``--mcp``.
* [``Fluint.Levels.*``](docs/articles/levels.md) are the modules of the level core: editing, operations, queries, export, pictures and commands for levels. [Prefabs](docs/articles/prefabs.md) and [materials](docs/articles/materials.md) are part of it, and so are the [looks](docs/articles/view-looks.md) of the views.
* [``Fluint.Chat``](docs/articles/chat.md) lets a person write to an AI agent that builds in the level. ``Fluint.Chat.Claude`` is the agent for Claude, ``Fluint.Chat.Connected`` lets an agent answer that you run yourself, ``Fluint.Chat.ClaudeCode`` runs the Claude Code that you have installed, and ``Fluint.Chat.Panel`` the panel.
* [``Fluint.Commander``](docs/articles/commander.md) is the box that finds everything, runs every command and asks the AI agent.
* [``Fluint.Showings``](docs/articles/show-me-how.md) shows how something is done, with the real tools and keys.
* [``Fluint.Secrets``](docs/articles/chat.md#keys) keeps API keys in the keychain of the system.
* [``Fluint.Multiplayer``](docs/articles/multiplayer.md) lets people build a level together, for now between programs on one computer.
* [``Fluint.Networking.Loopback``](docs/articles/networking.md) carries messages between programs on one computer.
* [``Fluint.Scripts.*``](docs/articles/scripts.md) are the modules for scripts, the language of Fluint for automata, simulations, living things and materials: a compiler, what plays them on a level, boxes, commands, and the [panel](docs/articles/script-panel.md) to draw them in. Scripts of a level can [share values](docs/articles/shared-values.md), and a surface can be made from them.
* [``Fluint.Machines.*``](docs/articles/machines.md) are the modules for levels that run: an exact engine for joints, gears, cables and cams, [loose things](docs/articles/loose-things.md) that fall and collide, [air](docs/articles/air.md) that they feel by their shape, operations, commands, and what the map editor shows of them.
* [``Fluint.Growing``](docs/articles/living-things.md) grows objects such as trees from a script and keeps them alive. [The brush](docs/articles/brush.md) paints with them.
* [``Fluint.VirtualFileSystem.Base``](docs/articles/project-files.md) is the module through which everything reads and writes the files of a project.
* [``Fluint.Tasks.Base``](.) is a module for creating scheduled tasks that run at Fluint's runtime.
* [``Fluint.Graphics.Base``](.) is a module with a canvas of pixels, and the frame rate in the window title.
* [``Fluint.UI.Base``](.) contains the ImGui layer with the look of the theme, and the panels with their docking, which people and agents use alike. See [the article](docs/articles/panels.md).
* [``Fluint.Editor.Map``](docs/articles/edit-mode.md) is the map editor. The article is about Edit mode, where one works on the corners, edges and faces of a block, and about going inside of a group.
* [``Fluint.Work.Base``](.) is a module that runs queued background jobs, in the style of BullMQ. See [the article](docs/articles/work-queue.md).
* [``Fluint.Work.Commands``](.) is a module that contains the console commands for the job queue (``work-list``, ``work-add`` and so on).
* [``Fluint.Modularity.Base``](.) is a module that builds other modules from source and swaps them in while Fluint runs. It is off unless started with ``--hotswap <folder>``. See [the article](docs/articles/module-hot-swap.md).

There are also engine modules, which house components for rendering in different APIs, and these include :
* [``Fluint.Graphics.API.Common``](.) holds everything the backends share: window, input, UI renderer, command recording, shaders and the shader compiler, and the core of the Metal and Vulkan backends.
* [``Fluint.Graphics.API.GLCommon``](.) holds what the OpenGL backends share.
* [``Fluint.Graphics.API.GL33``](.) is the OpenGL 3.3 backend and the default one. It also runs on macOS.
* [``Fluint.Graphics.API.GL46``](.) is the OpenGL 4.6 backend. It only replaces the calls that differ from 3.3, needs Windows or Linux, and has not been run on real hardware yet.
* [``Fluint.Graphics.API.Metal``](.) is the Metal backend, for macOS.
* [``Fluint.Graphics.API.VK``](.) is the Vulkan 1.3 backend. On macOS it runs on MoltenVK, which comes with it.
* [``Fluint.Graphics.API.D3D11``](.) **[NOT STARTED]** is the placeholder for a Direct3D 11 backend.
* [``Fluint.Graphics.API.D3D12``](.) **[NOT STARTED]** is the placeholder for a Direct3D 12 backend.
* ``Fluint.Graphics.API.WebGL``, in `browser`, is the WebGL2 backend, for [Fluint in a browser](docs/articles/browser.md).

One backend is active at a time. Choose it when starting the editor: `./run.sh --backend Metal` (or `GL33`, `GL46`, `Vulkan`).

## Commands

Everything typed at the ``λ`` prompt is a command. ``list`` shows them all, ``help <command>`` explains one, and Tab completes a command name. Arguments are given in order or by name:

```
level-grid 0.25 on
level-grid --size 0.25 --snapping on
```

A command is a class in any module that declares its name, what it does, how much it may do, and its parameters. Help, argument checking, completion and the tool list for AI agents are all generated from that one declaration:

```csharp
[Command("level-grid", "Sets your own grid.", Access = CommandAccess.Write)]
public class LevelGridCommand : Command<LevelGridCommand.Arguments>
{
    public sealed class Arguments
    {
        [Parameter("Distance between grid lines in metres.", Minimum = 0, Maximum = 1024)]
        public required float Size { get; init; }
        // A property without 'required' is optional; its initial value is the default.
    }

    public override CommandResult Run(Arguments arguments) { ... }
}
```

Every command has an access level: ``Read`` (only looks), ``Write`` (changes the editor or the level) or ``Dangerous`` (ends the program, touches files or the network, blocks, or runs other commands). A command that declares nothing is ``Dangerous``.

## Theme
All of Fluint has one theme: named roles for colours (``accent``, ``panel``, ``text``, ``problem``, the axes, ...) and for sizes (``window_padding``, ``frame_rounding``, ...). It is in ``configs/UI/ThemeConfiguration.json`` next to the program. It only has what differs from the defaults, for example ``{ "Version": 2, "Colors": { "Accent": "#800080" }, "Sizes": { "FrameRounding": 4 } }``; the command ``theme`` shows every name with its value and default. Edit that file while Fluint runs and the window follows; a value that makes no sense is reported and does not count.

There are looks to choose: ``lavender``, which is the default, and ``purple``, which was it before. Choosing one replaces every colour and size.

To play with it, open View > Panels > Theme: every colour with a picker and every size with a slider. The window follows while you drag, what you choose is saved, and Undo takes a whole drag back.

The same from the console, or for an AI agent: ``theme`` lists the roles, ``theme-set accent=#800080 window_padding=12,12`` changes some, ``theme-reset accent`` brings back a default, ``theme-use purple`` chooses a look, and ``theme-undo`` takes back the last change. It has its own undo because a colour is not part of a level.

A module takes ``ITheme`` in its constructor and asks for a role, never for a colour of its own. Whoever keeps something made from the theme compares ``Current.Version`` and makes it again when the number changed.

## Languages

The English text stands in the code beside its name, so it is never missing:

```csharp
texts.Fetch("map.tool.block", "Block")
```

A translation replaces it. It comes from ``langs/<language>.json`` next to the program, or from a module with an ``ITranslationPack``; the file wins. Fetch the text on every frame instead of keeping it, and a new language shows at once. ``language load fr`` switches, ``language record map.tool.block Bloc`` stores a text.

## AI agents (MCP)

Fluint can offer its commands to an AI agent as tools, using the [Model Context Protocol](https://modelcontextprotocol.io). The server is off by default. Start Fluint (the editor or the console-only ``Fluint.SDK``) with ``--mcp`` to switch it on; ``--mcp-port 5000`` picks another port than 47130.

```
cd output/debug/AnyCPU
dotnet Fluint.SDK.dll --mcp
```

It listens on ``http://127.0.0.1:47130/mcp``, which only programs on this computer can reach, and asks every caller for a token. The token is created on first start in the file ``mcp-token`` next to the executable, readable by you only. The start-up log prints the address, the token's location and the line that connects Claude Code:

```
claude mcp add --transport http fluint http://127.0.0.1:47130/mcp --header "Authorization: Bearer $(cat output/debug/AnyCPU/mcp-token)"
```

An agent is offered the ``Read`` and ``Write`` commands. ``Dangerous`` ones (and ``sql``, which shows raw tables) are hidden from it unless you name them in ``configs/CommandGatewayConfiguration.json``:

```json
{ "AllowedForAgents": ["work-retry"] }
```

An agent can also write modules, such as a new tool for the map editor, when Fluint is started with ``--hotswap <folder>``. Their code only runs after you allow it in the window, each time. See [the article](docs/articles/module-hot-swap.md).

You see [where an agent works](docs/articles/cursors.md): it has a cursor with its name in the views, and it can ask where you point.

Every call, from an agent or from the console, is appended to ``logs/command-audit.jsonl``: who asked, which command, with which arguments, and how it ended. To remove the feature entirely, start with ``--disable-module Fluint.Mcp.Base``.

## License

Fluint is released under the [MIT License](LICENSE). Code taken from other projects is credited in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Copyright (C) Yaman Alhalabi 2020-2026
