# Project files

A project is a normal folder, so Git works with it from the first day:

```
house/
  .gitignore
  .gitattributes
  levels/house.level
  flows/life.flow
  prefabs/door.prefab
  textures/brick.png
  chats/              what was said with agents, which they can read and not change
  exports/            made by level-export, ignored by Git
  pictures/           made by level-picture and map-screenshot, ignored by Git
  .trash/             deleted files, ignored by Git
```

`--project <folder>` chooses it. Without that it is `projects` next to the program.

## For modules: `IVirtualFileSystem`

Everything that reads or writes a file of the project goes through `IVirtualFileSystem` in `Fluint.Layer`, never through `System.IO`. Today `Fluint.VirtualFileSystem.Base` keeps the files in a folder. Something that packs a project into one file can replace it later, and no caller changes.

```csharp
public sealed class BrickCounter(IVirtualFileSystem project)
{
    private long _seen = -1;
    private int _count;

    public int Count
    {
        get
        {
            if (project.Revision is var now && now != _seen)
            {
                _seen = now;
                _count = project.List("textures").Count(file => file.Name.StartsWith("brick"));
            }

            return _count;
        }
    }
}
```

There is no event. A subscription would keep a replaced module in memory, so callers compare `Revision`. It also goes up when another program changed something, such as a Git checkout or an image editor. Somebody has to ask for that: then the folder is looked through on another thread, at most four times a second, and less often when the project is so large that looking takes long. Asking costs next to nothing, so it may be done on every frame.

## Paths

A file has exactly one path, so paths can be compared as text.

- Relative to the project, with `/` on every system. No `..`, no absolute paths, no `\`.
- **Capitals count everywhere.** `Brick.png` for a file called `brick.png` is refused with the right spelling. Windows and macOS would find it, and the project would break on Linux. `Move` can change the capitals of a name.
- A new name has to work on Windows, macOS and Linux: no `: * ? " < > |`, no space or dot at the end, no `con` or `aux.png`.
- Names that start with a dot are not part of the project. `.git` can be neither seen nor changed.
- Links are not part of the project, wherever they lead.
- Folders that Fluint loads code from are closed: the source of modules (`--hotswap`), the modules, and the program itself, should they be inside the project.

## Writing and deleting

A file is first written beside its place and then moved over the old one, so nobody ever sees half a file.

Deleting moves to `.trash/<date and time>/<path>`. To get something back, move it out by hand, or use `file-move` with the path that `file-delete` answered. The trash is never emptied by itself. `trash-empty` or the button in the [Files panel](#the-files-panel) does it, and only for a person.

The `.gitignore` and the `.gitattributes` are written together with the first folder of a project, each if there is none. They are never changed afterwards. The second one keeps the line ends of `.level` and `.prefab` files the same on every system, so that Git on Windows does not show every line as changed. Fluint does not run Git.

Agents cannot change anything in `chats`, however they try: every write, move and deletion that a command of an agent asks for is refused by `IVirtualFileSystem` itself. They can read it.

## The Files panel

Files is along the bottom of both built-in workspaces. Somebody whose layout is already saved finds it under View > Panels. On the left are the folders, beside them what is in the chosen one as pictures: an image or a material as it looks, a level or a prefab as a small drawing. Larger levels (over 1 MB) only have an icon, because reading them would hold up a frame.

| To | |
|---|---|
| open a level or a prefab | double click it. A level with unsaved changes asks first, as with File > Open |
| place a prefab | drag it into a view. It becomes a [linked copy](prefabs.md) where it is let go, in one undo step |
| move something | drag it onto a folder, on the left, in the list or in the path above it |
| go up | press a part of the path |
| rename, delete, make a folder | the buttons above, of which two are there while something is selected, or a click with the right button. The ending of a file stays as it is |
| see all of one kind | Levels, Flows, Prefabs or Materials at the top show those of the whole project. All goes back to the folder |
| find something | type a part of its name. The whole project is searched |
| get rid of deleted files | Empty trash. The button is there when there is something in the trash |

Esc puts back what is being dragged. Levels of an older version (`.fluint`) are grey and marked as old; they can still be opened.

The panel reads folders and pictures on other threads, so a folder with thousands of files does not hold up a frame. Changes made by Git or another program appear by themselves. Everything it does goes through the commands below, so the same rules hold, and an agent can use the panel as well, except for deleting and the trash.

## Commands

| Command | |
|---|---|
| `files [folder] --all` | lists files with their sizes, at most 300 |
| `file-read <path> --from 1 --lines 500` | shows a text file, at most about 50,000 characters at once |
| `file-write <path> <text>` | writes `.level`, `.flow`, `.prefab`, `.material`, `.json`, `.txt`, `.md` or `.csv` |
| `file-move <from> <to>` | moves or renames, and brings back from the trash |
| `file-delete <path>` | moves to the trash |
| `folder-create <path>` | makes a folder, and those around it |
| `file-place <file> <x> <y> <z>` | places a file in the current level, as when it is dragged into a view |
| `trash-empty` | empties the trash for good; not for agents |

Agents may use all of them except `trash-empty`, so they are careful:

- Only data can be written, no scripts or libraries, and a move cannot change the ending.
- Nothing is replaced without `--overwrite`, and then the old file goes to the trash.
- A level that is open with unsaved changes is not written, and an open level is not deleted. When one is moved, the open level follows.
- A [prefab](prefabs.md) that has copies in some level is only moved or deleted with `--break-links`. The same goes for a [material](materials.md) that is used.
- A level that was written but cannot be opened is reported at once, with the line.
