# The Commander

One box to find anything in Fluint, run any command, or ask the AI agent.

## Try it

1. Press **Cmd+K** (Ctrl+K on Windows and Linux). It works everywhere, also while you write in a field. The key can be changed like the others; its action is `map.commander`. In the menu it is **Edit → Search and run…**
2. Type a part of a name. Parts can be in any order (`door front`), the first letters are enough (`fd`), and a small mistake does no harm (`wlal`).
3. **Enter** takes the row that is marked, which is the first one until you move with the arrows. The mouse works too.
4. **Esc**, a click outside or the key again closes it, and you go on typing where you were.

| Choose | And it |
|---|---|
| an object | is selected and shown in the views, whatever tool was in your hand |
| Select all | selects everything whose name fits |
| a command | runs |
| something from a menu | does what the menu does |
| a tool | is in your hand |
| a file or a script | opens |
| a panel | opens, or comes to the front |

Rows show their keys: the one that does it at any time, and the letters on [the wheel](wheel.md). Next time you need no box.
All keys at once are on [a picture of the keyboard](key-map.md): press `/`, or type *keys*, *shortcuts* or *cheat sheet*.

**Objects** come first when their name fits well. They are found by name also inside groups and prefabs; for something in a prefab the copy is selected. When several fit, the second row
is **Select all**, and **Shift+Enter** takes it from anywhere. **Cmd+click** adds an object to the selection and leaves the box open. In the panel Objects, Enter in the search field selects everything that it shows.

**Other words** work too: *engine* finds Motor, *scale* finds Resize, *glue* finds Fixed. What is really called that comes before.

Before you type, the box has what you used last, and the panels where most work begins. What you used last also comes first when you search. That is remembered for each project on this computer, not in the level.

What a tool is in the middle of stays as it is while the box is open. While you hold a mouse button the key does nothing. While you draw or move something, the box can be opened, but nothing of the editor can be chosen until that is finished.

## Ask how something is done

`how do I cut a door into a wall?` has an answer in the box, and **Show me** below it plays it with the real tools. See [Show me how](show-me-how.md).

## Commands with values

A command that needs values asks for them one after another, and says what each one is and what it can be. **Backspace** in an empty field goes back to the one before. If you know them, type the whole line, like on the console:

```
level-open levels/house.level
level-grid --size 0.5
```

What the command says appears in the line at the bottom. A change to the level is a step in your own undo list, like one with the mouse. A command that can reach beyond the editor says so first and needs a second Enter.

## Ask the agent

The last row is always **Ask the agent**, with what you typed. **Cmd+Enter** takes it at once. Nothing is sent before you choose it. When nothing was found it is the only row, so Enter takes it, but only after it has been on the screen for a moment.

It is a message in an ordinary [chat](chat.md): the same agent, the same rights, the same questions before code of an agent runs. What is selected and where you are looking goes along. Each question begins a new chat.

The answer is a line at the bottom. While the agent works it says what it does, and **Stop** ends it. Then it shows the first sentence, how much was changed, **Undo**, and **Reply**, which opens the box again for the same chat. A click on the text opens the whole chat. The line fades after a few seconds. It stays while the mouse is on it, while a question waits for you, and when the answer ends with a question.

Without an agent, or without its key, nothing is sent: the chat opens with your text in it.

## For agents

An agent reads and uses the box through `panel-read`, `panel-set` and `panel-press`, with the panel `commander`. It types into a page of its own, so your box does not change. What it chooses runs with its own rights. It cannot ask an agent, and it cannot use the menus; those rows are marked `person_only`.

## Let more be found

What can be found comes from sources. A source is a module with one class, and Fluint finds it by itself. This one finds the stages of a game:

```csharp
public sealed class StageSource : IFindSource
{
    private static readonly IReadOnlyList<string> Stages = ["Harbour", "Lighthouse", "Old mill"];

    public string Id => "game.stages";

    public string Title => "Stages";

    public Func<FindRequest, IReadOnlyList<Found>> Look()
    {
        return Search;
    }

    public Task<FoundOutcome> Choose(Found found, FoundChoice choice)
    {
        return Task.FromResult(new FoundOutcome($"{found.Title} begins."));
    }

    private static IReadOnlyList<Found> Search(FindRequest request)
    {
        return request.Best(Stages, stage => stage, stage => (stage, null),
            (stage, match) => new Found(stage, stage, match.Score) { Marked = match.Marked });
    }
}
```

- `Look` is called on the main thread, at each letter and twice a second. It takes what it needs, quickly, and returns the search. Return the same one as long as nothing has changed, or it is searched again each time.
- The search runs on another thread, so it must not touch the level. Take a copy of the names in `Look`.
- `Choose` runs on the main thread. `choice.By` says for whom: what an agent may not do has to be refused here.
- `Best` takes other words as its last argument. A match in the name always comes before one in those.
- `Found.Keys` are shown at the end of the row, each in a small box.
- A result with an `Answer` shows it below its title while it is marked, with a button for each of its `Ways`. Enter takes the first and Shift+Enter the second. `choice.Way` says which one it was.
- A source that fails or is slow does not hold up the others. The box says which one it is.

`IFinder` is the search without the box, for another way to show it.

## What is where

| Contract in `Fluint.Layer` | For |
|---|---|
| `IFindSource` | something that can be found |
| `IFinder` | asks all sources and puts the best first |
| `IPanelOverlay` | a panel that lies over the others, like the box and the line |
| `IPanelOverlays` | draws them; the window of the editor calls it |

The box, the line, and the sources for commands and panels are in `Fluint.Commander`. Those for objects, menus, tools and files are in `Fluint.Editor.Map`, because they belong to it. The editor works without `Fluint.Commander`; then the key does nothing.
