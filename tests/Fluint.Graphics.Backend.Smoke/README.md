# Graphics backend smoke test

A console program that drives an OpenGL backend through the graphics contracts (`IGraphicsFactory`,
`ICommandList`, ...) without starting the editor. It opens a hidden window, draws small scenes into a 64x64
off-screen target and compares individual pixels with what the contract says they should be.

```sh
dotnet run --project tests/Fluint.Graphics.Backend.Smoke -- GL33
dotnet run --project tests/Fluint.Graphics.Backend.Smoke -- GL46
```

Add `--verbose` to see what the backend logs and a stack trace for each failed check.

| Exit code | Meaning |
|---|---|
| 0 | every check passed |
| 1 | at least one check failed |
| 2 | unknown backend name |
| 3 | this machine cannot create the OpenGL context the backend needs |

`GL46` ends with exit code 3 on macOS, which stops at OpenGL 4.1. Run it on Windows or Linux to exercise the
direct-state-access code in `GL46Device`.

## Why it is not an xunit project

GLFW only creates windows on the process's main thread, and test runners execute tests on worker threads. The
program also needs a display and a GPU driver, so it is kept out of `Fluint.sln` and out of `dotnet test`.

## What a new backend gets from it

Every check goes through the contracts only. The few direct OpenGL calls are in `Suite.Read` (copying the
target back) and in the device setup in `Program.cs`. A backend for another API can reuse the checks by supplying
those two pieces.
