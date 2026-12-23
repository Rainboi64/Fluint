# Graphics backend smoke test

A console program that drives a graphics backend through the graphics contracts (`IGraphicsFactory`,
`ICommandList`, ...) without starting the editor. It opens a hidden window, draws small scenes into a 64x64
off-screen target and compares individual pixels with what the contract says they should be.

```sh
dotnet run --project tests/Fluint.Graphics.Backend.Smoke -- GL33     # or GL46, Metal, VK
```

Add `--verbose` to see what the backend logs and a stack trace for each failed check.

| Exit code | Meaning |
|---|---|
| 0 | every check passed |
| 1 | at least one check failed |
| 2 | unknown backend name |
| 3 | this machine cannot run the backend |

`GL46` ends with exit code 3 on macOS, which stops at OpenGL 4.1.

## Comparing backends

`--scene picture.png` draws a scene with the editor's own renderers and UI and saves it. Two backends should give
the same picture. The grid may differ slightly where lines cross: they lie in one plane, so rounding in the depth
test decides which one is on top. Add `--frames 5000` to run for longer and print memory use along the way.

## Letting the API check the backend

Correct pixels on one machine do not prove that an API is used correctly. Metal and Vulkan have checkers for that:

```sh
MTL_DEBUG_LAYER=1 MTL_SHADER_VALIDATION=1 dotnet run --project tests/Fluint.Graphics.Backend.Smoke -- Metal
FLUINT_VULKAN_VALIDATION=1 VK_LAYER_VALIDATE_SYNC=1 dotnet run --project tests/Fluint.Graphics.Backend.Smoke -- VK
```

The Vulkan one needs the Khronos validation layer and loader (part of the Vulkan SDK). On macOS, also point
`FLUINT_VULKAN_LIBRARY` at the SDK's `libvulkan.1.dylib`, because the bundled MoltenVK does not load layers.

## Why it is not an xunit project

GLFW only creates windows on the process's main thread, and test runners execute tests on worker threads. The
program also needs a display and a GPU driver, so it is kept out of `Fluint.sln` and out of `dotnet test`.
