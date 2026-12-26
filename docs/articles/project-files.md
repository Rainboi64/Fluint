# Project files

A project is a normal folder, so Git works with it from the first day:

```
house/
  .gitignore
  .gitattributes
  levels/house.level
  scripts/life.script
  prefabs/door.prefab
  textures/brick.png
  chats/              what was said with agents, which they can read and not change
  exports/            made by level-export, ignored by Git
  pictures/           made by level-picture and map-screenshot, ignored by Git
  .trash/             deleted files, ignored by Git
```

`--project <folder>` chooses it. Without that it is `projects` next to the program, and Fluint opens with the [start screen](start-screen.md).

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

Deleting moves to `.trash/<date and time>/<path>`. To get something back, move it out by hand, or use `file-move` with the path that `file-delete` answered. The trash is never emptied by itself. `trash-empty` or the menu in the [Files panel](#the-files-panel) does it, and only for a person.

The `.gitignore` and the `.gitattributes` are written together with the first folder of a project, each if there is none. They are never changed afterwards. The second one keeps the line ends of `.level` and `.prefab` files the same on every system, so that Git on Windows does not show every line as changed. Fluint does not run Git.

Agents cannot change anything in `chats`, however they try: every write, move and deletion that a command of an agent asks for is refused by `IVirtualFileSystem` itself. They can read it.

## The Files panel

Cmd+3 (Ctrl+3 on Windows and Linux) opens Files along the bottom. It shows what the project is made of as pictures: a level or a prefab as a small drawing, a script as its boxes and wires, a material as it looks. Which folder they are in does not matter. Files over 1 MB only have an icon, because reading them would hold up a frame.

| To | |
|---|---|
| open a level or a prefab | double click it. A level with unsaved changes asks first, as with File > Open |
| place a prefab | drag it into a view. It becomes a [linked copy](prefabs.md) where it is let go, in one undo step |
| see one kind | Levels, Scripts, Prefabs or Materials at the top. All shows them together |
| see the folders | Folders at the top shows one folder at a time, with every file in it and the path above |
| move something | in Folders, drag it onto a folder or onto a part of the path |
| rename, delete, make a folder, find the folder of a file | a click with the right button. The ending of a file stays as it is |
| find something | type a part of its name. The whole project is searched, files of other kinds too |
| get rid of deleted files | Empty trash, in Folders. It is there when there is something in the trash |

Esc puts back what is being dragged. Levels of an older version (`.fluint`) are grey and marked as old; they can still be opened. A `.flow` file of an older version is grey too: a double click makes [a script of it](old-flows.md), and the old file stays.

The panel reads folders and pictures on other threads, so a folder with thousands of files does not hold up a frame. Changes made by Git or another program appear by themselves. Everything it does goes through the commands below, so the same rules hold, and an agent can use the panel as well, except for deleting and the trash.

## Commands

| Command | |
|---|---|
| `files [folder] --all` | lists files with their sizes, at most 300 |
| `file-read <path> --from 1 --lines 500` | shows a text file, at most about 50,000 characters at once |
| `file-write <path> <text>` | writes `.level`, `.script`, `.prefab`, `.material`, `.json`, `.txt`, `.md` or `.csv` |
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
