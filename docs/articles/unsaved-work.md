# Unsaved work after a crash

Fluint keeps a copy of every open level and prefab that is not saved. When it ends unexpectedly, it offers them at the next start.

While you work you see nothing of it. A copy is no save: your file is not touched, nothing is put into your project, and the level still counts as not saved.

![The start screen with unsaved work](images/unsaved-work/start-screen.jpg)

| | |
|---|---|
| **Open**, or Enter | opens the levels as they were, with their own files and not saved. Save writes to the right place. If the file was changed meanwhile, saving asks as always |
| **Throw away** | takes it off the list. **Bring back** on the start screen, or **Undo** in the message, undoes that until you close Fluint. Then it is deleted |
| nothing | it is offered again at the next start |

There is one row for each Fluint that has crashed, and it opens everything that one had not saved. When you started with `--project`, a small notice at the top says the same. It does not block anything, and **Not now** closes it until the next start.

![The notice](images/unsaved-work/notice.jpg)

After a normal end there is nothing to offer, because you were asked about every level.

## What is kept, and when

- A copy is written 1.5 seconds after your last change, and after 15 seconds when you work without a pause. Nothing is written when nothing has changed.
- What you are dragging is not kept before you let go.
- **The undo steps are not in it.** Neither are levels that were open and saved.
- A shared level is kept by its host, not by guests.
- When a copy cannot be written, for example because the disk is full, Fluint says so once and tries again every 30 seconds. Work goes on.
- The page in a browser [keeps whole projects](browser.md) in its own way.
- Fluint without a window (`Fluint.SDK`) keeps nothing.

## Where it is

In the folder `kept` beside `fluint-state.db`, next to the program. So only the same installed Fluint offers it. Each running Fluint has a folder of its own in there. The system holds a lock on it for as long as that program lives, so another Fluint never takes work that is still being done.

A copy is about as large as the file of its level, and there is one for each level that is not saved. It goes when the level is saved, closed or thrown away. Work that nobody opens and nobody throws away stays.

A copy that cannot be read is renamed to `.unreadable` and not deleted. Fluint says where it is.

## Commands

| Command | |
|---|---|
| `kept` | lists what is kept now, what was left behind, and what was thrown away |
| `kept-open <number>` | opens what was left behind. Refused while something open is not saved |
| `kept-throw-away <number>` | not for agents, unless the person has allowed it |
| `kept-bring-back <number>` | offers it again |

## For modules

`IKeptWork` in `Fluint.Layer` has the offers, and `Fluint.Levels.Keeping` does it. The host gives it a place with `IKeptFiles`; without one nothing is kept. Which copy belongs to which level is in `LevelWorkspace.Kept`, so the module can be replaced while Fluint runs.

Between two frames only what has changed is read, in slices of 0.4 ms, with `LevelFollower`. `ILevelDocuments.Draft` then makes only the lines of those objects anew, and the file is written on another thread: under another name first, and renamed when all of it is on the disk.
