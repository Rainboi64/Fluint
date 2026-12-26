## What is Fluint

This project was born out of the frustrations of the cumbersome, non-intuitive, level design process that modern 3D tools provide. our mission with this project is to build a utility that's aimed at making the level design process as efficient and mindless as possible, we want to provide powerful yet fluent tools for the designer.

## The Fluint paradigm

Fluint is created around the philosophy of superflexiblity. at it's core `Fluint.Layer` has an interface specification that specifies all the functionality of fluint, in it is also built a math library, some useful helper functions and a dynamic dependency injection container which loads all the classes, and modules at runtime, allowing for the superflexible nature of fluint. in fluint if you can see it, you can mod it.

## Project Status

work on this project is very slow since am doing other stuff. and it's honestly not a top priority.
coding on this is generally for fun. feel free to contirbute.

## Building

Fluint has scripts to automatically build and setup the file structure, mainly fluint has two important build configurations `Release With Modules Setup` and `Debug With Modules Setup` these two build configuration will automatically copy the modules into the defualt `(SlnDir)/output/<debug or release>/AnyCPU/base/` directory.

included is also a shell script for building and running fluint in the output directory.

These two configurations, and so `./build.sh` and `./run.sh`, build everything in `src` but not the tests or `Game`. `dotnet build` without a configuration builds the whole solution, tests included, and `dotnet test tests/<name>` builds what that test needs. `dotnet sln add` puts a new project into every configuration. That is right for a module; for a test project, remove its `With Modules Setup` lines that end in `Build.0` from `Fluint.sln`. `SolutionTests` in `tests/Fluint.Layer.Tests` names them if they were forgotten.

## Running

`./run.sh` builds Fluint and starts the editor. Nothing has to be copied by hand: native libraries are found inside the modules folder. It opens the map editor.

It starts an optimised program from `output/debug/AnyCPU`. To go through the code step by step with a debugger, start it with `./run.sh --unoptimised`: the same place with the same projects, but several times slower. Modules that are compiled while Fluint runs are optimised when Fluint itself is.

## Modules

you can access the `Fluint.Layer` documentation by clicking [here](.).

Currently these modules include :

- [`Fluint.Configuration.Base`](.) is a module that implements tools for storing, reading, and writing configurations, and themes in real-time.
- [`Fluint.Diagnostics.Base`](.) is a module that implements tools for logging, and debugging.
- [`Fluint.Input.Base`](.) is a module that implements mouse, and keyboard input into Fluint.
- [`Fluint.IO.Base`](.) is a module that opens model files with Assimp. Nothing uses it yet; importing models into a level will.
- [`Fluint.Localization.Base`](.) is a module that implements a localization/globalization system into fluint, with expandability in mind.
- [`Fluint.Scripts.*`](articles/scripts.md) are the modules for scripts, the language of Fluint for automata, simulations, living things and materials: a compiler, what plays them on a level, boxes, commands, and the [panel](articles/script-panel.md) to draw them in.
- [`Fluint.Machines.*`](articles/machines.md) are the modules for mechanisms that run: an exact engine for joints, gears, cables and cams, operations, commands, and what the map editor shows of them.
- [`Fluint.Growing`](articles/living-things.md) grows objects such as trees from a script and keeps them alive. [The brush](articles/brush.md) paints with them.
- [`Fluint.Chat`](articles/chat.md) is a module that lets a person write to an AI agent that builds in the level. `Fluint.Chat.Claude` is the agent for Claude, `Fluint.Chat.Connected` lets an agent answer that you run yourself, `Fluint.Chat.ClaudeCode` runs the Claude Code that you have installed, and `Fluint.Chat.Panel` the panel.
- [`Fluint.Levels.Looks`](articles/view-looks.md) is a module with the ways a view can draw a level: lines, X-ray, blueprint, sketch and more.
- [`Fluint.Commander`](articles/commander.md) is a module with the box that finds everything, runs every command and asks the AI agent.
- [`Fluint.Secrets`](articles/chat.md#keys) is a module that keeps API keys in the keychain of the system.
- [`Fluint.Multiplayer`](articles/multiplayer.md) is a module that lets people build a level together, for now between programs on one computer.
- [The start screen](articles/start-screen.md): what Fluint opens with, samples from modules, and something to build for new people.
- [Cursors of others](articles/cursors.md): where agents work in the level, and how they see where you point.
- [`Fluint.Networking.Loopback`](articles/networking.md) is a module that carries messages between programs on one computer.
- [`Fluint.SDK.Base`](.) is a module that provides a toolset to make the debugging and module creation process for developers and third-parties easier.
- [`Fluint.Tasks.Base`](.) is a module for creating scheduled tasks that run at Fluint's runtime.
- [`Fluint.Graphics.Base`](.) is a module with a canvas of pixels, and the frame rate in the window title.
- [`Fluint.UI.Base`](.) contains the ImGui layer with the look of the theme, and the [panels](articles/panels.md), such as the [views](articles/views.md) of the level and how one [moves around](articles/moving-around.md) in them, the [wheel](articles/wheel.md) with the edits around the mouse, and a [keyboard](articles/key-map.md) that says what every key does.
- [`Fluint.Measuring`](.) and `Fluint.Measuring.Editor` contain [measuring](articles/measuring.md): guides to snap to, and dimensions that follow what they measure.

There are also engine modules, which house components for rendering in different APIs, and these include :

- [`Fluint.Graphics.API.Common`](.) holds everything the backends share: window, input, UI renderer, command recording, shaders and the shader compiler, and the core of the Metal and Vulkan backends.
- [`Fluint.Graphics.API.GLCommon`](.) holds what the OpenGL backends share.
- [`Fluint.Graphics.API.GL33`](.) is the OpenGL 3.3 backend and the default one. It also runs on macOS.
- [`Fluint.Graphics.API.GL46`](.) is the OpenGL 4.6 backend. It only replaces the calls that differ from 3.3, needs Windows or Linux, and has not been run on real hardware yet.
- [`Fluint.Graphics.API.Metal`](.) is the Metal backend, for macOS.
- [`Fluint.Graphics.API.VK`](.) is the Vulkan 1.3 backend. On macOS it runs on MoltenVK, which comes with it.
- [`Fluint.Graphics.API.D3D11`](.) **[NOT STARTED]** is the placeholder for a Direct3D 11 backend.
- [`Fluint.Graphics.API.D3D12`](.) **[NOT STARTED]** is the placeholder for a Direct3D 12 backend.
- `Fluint.Graphics.API.WebGL`, in `browser`, is the WebGL2 backend, for [Fluint in a browser](articles/browser.md).

One backend is active at a time. Choose it when starting the editor: `./run.sh --backend Metal` (or `GL33`, `GL46`, `Vulkan`).

Copyright (C) Yaman Alhalabi 2022
