# Replacing modules while Fluint runs

A module can be written, built, tried and swapped in without a restart. The parts of the program that use it carry
on with the new version.

> [!WARNING]
> **A module's code runs with all of your permissions.** It can read and delete your files, and it can crash or
> hang Fluint. .NET has no sandbox inside a process, so nothing described here protects you from a module that
> means harm. Trying a version in a separate process first catches mistakes, not bad intentions. Only build source
> you would also run as a program.

This is why it is off unless you ask for it.

## Try it

```
Fluint.SDK --hotswap ~/fluint-modules

λ module-create My.Greeter
λ module-update My.Greeter        builds, tests and swaps it in
λ greeter Sam
Hello, Sam!
```

Change `Hello` in `~/fluint-modules/My.Greeter/GreeterCommand.cs` (and in its test), run `module-update My.Greeter`
again, and `greeter Sam` gives the new answer in the same process.

| Command | |
|---|---|
| `module-list` | every module, its version, whether it can be swapped and why |
| `module-create`, `module-files`, `module-read`, `module-write` | work with source, only inside the folder given to `--hotswap` |
| `module-build`, `module-test`, `module-swap` | the three steps by themselves |
| `module-update` | all three, stopping at the first that fails |
| `module-rollback`, `module-versions` | go back, and see what there is to go back to. `module-swap X 0` returns to the version that came with Fluint |
| `module-watch` | update on every save |
| `module-log` | what was done, and by whom |

All of them are marked `Dangerous`. An agent connected through MCP does not see them unless you add them to
`AllowedForAgents`, and even then they do nothing without `--hotswap`.

To change a module that comes with Fluint, copy its folder from `src/` into your folder. The name decides which
module is replaced.

## Which modules can be swapped

A module says so itself, in one line:

```csharp
[assembly: ModuleSwap(SwapLevel.Live)]
```

| Level | Meaning |
|---|---|
| `Live` | can be swapped while the program runs |
| `SubsystemRestart` | the window or the graphics would have to restart. Fluint cannot do that yet, so it is refused |
| `RestartRequired` | the default, and what every module gets that is used by another module directly |

## Rules for a swappable module

1. **Reference only `Fluint.Layer`.** Two modules that share classes cannot be separated. Talk through interfaces.
2. **Undo in `Dispose` what you started**: threads, timers, open ports, files.
3. **Do not leave anything of yours in something that stays.** Static events, static lists and caches of other
   libraries keep the whole old version in memory. Event handlers on *modules* are removed for you.
4. **Do not give your own classes to Newtonsoft.Json** or keep them in `IConfigurationManager`. Newtonsoft
   remembers every class for good. System.Text.Json is fine.
5. **Do not keep what the container gave you, if it can go away.** A singleton is safe to keep: you get a
   forwarding object that always leads to the current version. For a transient module use `packet.Own<T>()`. For a
   list of instanced modules use `packet.ViewInstances(...)` instead of copying `GetInstances()`.
6. **State that must survive** goes into the document, the ECS registry or the application storage. For small
   things implement `IHandoverState`: the old object writes text, the new one reads it.
7. **A component** is moved to its new version field by field, by name. Use plain fields.
8. **A job handler** must pass on its cancellation token. A swap interrupts the job and the new version runs it
   again. If the handler does not stop within two seconds, the swap is refused.
9. **Put DLLs only you need in a folder called `lib`.** A `PackageReference` works for libraries Fluint ships
   itself; nothing is downloaded. Source generators do not run.
10. **Write a test** (`[ModuleTest]`). It costs nothing at run time and is what stops a broken version.

When a rule is broken the swap still works, but the report says `OLD VERSION STILL IN MEMORY`, with the best guess
at what holds on to it.

## What a swap does

1. Loads the new DLL next to the old one and checks that everything it uses in `Fluint.Layer` exists. A module
   built against another version is refused, with the name of the missing member.
2. Pauses calls into the old singletons and waits for running ones. Interrupts jobs that run in the module.
3. Asks the old objects for their state, moves components, and builds the new objects.
4. Switches. If anything before this fails, everything is put back and the old version goes on.
5. Disposes the old objects, unloads the old DLL and checks that it is really gone.

Steps 2 to 4 happen between two frames on the main thread and usually take a few milliseconds.

## When it goes wrong

* **The new version is broken**: `module-rollback`.
* **Fluint crashed, or hung and was ended with Ctrl+C, after a swap**: the next start goes back by itself to the
  last set of versions with which Fluint ended normally, and says so. Ctrl+C at an idle prompt counts too, because
  Fluint cannot tell the difference. Use `exit`.
* **Fluint does not start**: `--safe-mode` ignores swapped modules and all stored choices for one run, and also
  works when the database is damaged. `--disable-module <name>` leaves out one module for one run.

## Where things are kept

Source is in your folder. Built versions are next to it in `.fluint/versions`, with a fingerprint: a file that was
changed afterwards is not loaded. Nothing is loaded from anywhere else. Old versions are not deleted automatically.

Which version is in use, the last good set, the log, disabled modules and preferred implementations are in the
application database. `moduleManifest.json` is imported once if it exists and not read any more; the modules are
found by looking through the `base` folder at every start.
