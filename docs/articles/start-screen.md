# The start screen

Fluint opens with a screen to choose from: a new level, what was open last, and some samples to play with. It is the same screen on the desktop and
[in a browser](browser.md).

![The start screen](images/start/desktop.png)

| | |
|---|---|
| **Enter** | goes on with what was open last. Without anything yet, it begins a new level |
| `N`, **New level** | an empty level |
| `O`, **Open…** | the levels of the project, and **Another folder…** for a project that is elsewhere. In a page: all projects |
| the arrows | choose another one, and Enter opens it |
| `Esc` | leaves the screen, to what is open behind it |
| **File → Start screen** | shows it again, at any time |

The keys can be changed like all others.

**Nothing gets lost.** What is open stays open behind the screen. When you choose something else, Fluint asks about what is not saved, as always. In a page there is nothing to ask, because
the browser keeps the project.

**A sample opens as a copy.** On the desktop the copies are in the folder `samples of mine` next to the program, one folder for each. A copy that you have not changed is used
again; beside one that you have changed comes a new one, with a number. In a page a sample becomes a project of yours with your first change, called like its card.

It opens as its card shows it, because its level [brings that view](views.md#the-view-that-a-level-opens-with). The look is **Render**, which only shows. Choose another look, such as Sketch, to work on the level in 3D; the other views are for
working at once.

**Another folder…** is in the dialog of **Open…** on the desktop, and shows the dialog of the system to choose a folder. Fluint opens the level in it that was changed last. An empty folder becomes a new project. In a folder with other things and no
level nothing is opened, and Fluint says so. It looks for levels directly in the folder and in `levels/`, not everywhere. On Linux the button needs `zenity` or `kdialog`.

**Last opened** are levels on the desktop, wherever their folder is: opening one also opens its project. Their pictures are taken from the 3D view two seconds after a level was opened or saved.
A level whose file is gone is not shown, and neither is a copy of a sample in which you have changed nothing. When two have the same name, a folder below the name tells them apart. In a page they are the projects that the browser keeps.

## When it is not shown

Whoever starts Fluint with `--project <folder>`, or a page with `?open=<sample>`, has said what to work on, so there is no start screen.

It is never in the way of a program either. An agent that opens a level or builds something while it is shown has given the window something to show, and the screen goes. The commands work the same with
the screen and without it.

| Command | |
|---|---|
| `start` | lists what the screen offers, and says whether it is shown |
| `start-open <name>` | opens a level that was open last, or a copy of a sample. When something is not saved, it refuses and says so |
| `start-show` | shows the screen. `start-show --hide` hides it |

## For modules

**A sample of your own.** Register an `ISampleSource`. The screen shows it beside the others, on the desktop and in a page, and it goes when the module goes.

```csharp
public sealed class Marbles : ISampleSource
{
    public IReadOnlyList<Sample> Samples { get; } =
    [
        new Sample("marbles", "Marble run", () => [new ProjectFile("levels/marbles.level", ReadLevel())])
        {
            Picture = ReadPicture,
            Place = 5
        }
    ];
}
```

To let a sample open with a view of its own, save one in its level, see [views](views.md#the-view-that-a-level-opens-with).

The files are only read when somebody opens the sample, and the picture when the screen is shown. Instead of a level there can be a file `operations.json` with the operations of
[`level-edit`](levels.md), from which the level is built.

The samples of Fluint are the folders in `samples/start`, for the desktop and the page. Each is a whole project with two more files: `sample.json` with its title and its place among the others, such as
`{ "title": "Chess", "place": 3 }`, and `sample.jpg` with its picture, five wide and three high. So another folder is another sample, and nothing else has to be changed. Everything in these five was built with the operations of `level-edit`:

| | shows |
|---|---|
| House with a garden | rooms, stairs, railings, furniture, images as materials, and one tree as a prefab, four times |
| Bearing with a shaft | turned and rounded parts, holes, a bolt as a prefab, and [dimensions](measuring.md) |
| Old street in the rain | three houses and a lantern as linked prefabs. The moss and the wet stones are [materials that are calculated](materials.md) |
| Chess | turned pieces, each a prefab, and a board of four squares that [repeat](repeat.md) |
| Sponza courtyard | [a whole building](prefabs.md#a-whole-building): two floors of arches from 16 linked prefabs, with one long side and one end mirrored, and with sun and lanterns |

**The screen itself.** Whether it is shown is in `LevelWorkspace.Start`, in the data of the host, so it stays when the module of the editor is replaced. The host shows it at the start. It goes by itself as soon as
another level is open or this one was changed.

The panel is an `IPanelOverlay` whose place has `Fills`: it takes the whole window, and what is in it stands in the middle, `Width` wide and `Height` high. Any module can make such a screen in the same way.
