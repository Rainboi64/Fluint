# What every key does

Press **/** and a keyboard shows what each key does at this moment.

![The keyboard in Edit mode, with six faces picked](images/key-map/edit-mode.png)

| | |
|---|---|
| tap `/` | the keyboard stays until the next key |
| hold `/` | it is there while you hold it |
| press a key, or click one on the picture | it closes, and the key does what it says |
| hold Shift, Cmd or Alt, or click one of them | what the keys do together with it |
| Esc | only closes it. What is selected stays selected |

It never gets in the way: a key does the same with the picture as without it.

It is also in the menu, on the [wheel](wheel.md) as `Q /`, in [Cmd+K](commander.md) as *What every key does*, and behind the small keyboard beside the menu.

## What it shows

- **Coloured** keys are for what you are doing now: for the selection, the tool in your hand, [Edit mode](edit-mode.md) or [walking](moving-around.md#walking).
- **Grey** keys always work.
- **Dim** keys do nothing now.

A key that has no place on the picture, such as Page Up, is written below it. If a key ever means two things at once, a line below says so.

When a panel has the keyboard, such as the [script panel](script-panel.md), the keys are those of the panel. Files and Objects have no keys of their own, so the keys of the view stay.

On the [start screen](start-screen.md) they are those of that screen.

Keys that you have changed are shown where they are now. The names on the keys are those of your keyboard layout, as far as the system tells them. A key belongs to its place: what is Q on an
American keyboard is called A on a French one, here and on the wheel. On a German keyboard the key for this picture is the one with the minus. The key can be changed like the others; its action is `map.keys`.

## For agents

`panel-keys <panel>` gives the same as text: for each key what it does, whether it is for this moment, and why it does not work now if it does not. `clashes` are keys that mean two things.

## For a tool or a panel

There is no list of keys for the picture. It asks `IPanelHost.ActionsOf(panel)`, like the wheel and the search. What has a key binding is there by itself.
A tool with keys that only it knows says them:

```csharp
public IReadOnlyList<PanelAction> ActionsOf(IMapContext context)
{
    return
    [
        new PanelAction("rope.knot", "Tie a knot here", Tie) { Keys = [KeyStroke.Of(Key.N)], Short = "Knot", IsForNow = true }
    ];
}
```

- Say only what works now. While the tool is in the hand, its keys come before those of the window.
- `Short` is what stands on the key. Without it the title is used, and that is often too long.
- `Run` is what a click on the key does.
- A panel says its keys the same way in `IEditorPanel.ActionsOf`.

A key in code is a place, named as on an American keyboard. `KeyNames.OnKeyboard` is what is printed there. Never read a key back from its name: a `KeyStroke` has both. `KeyDrawing` draws a single key for everybody who wants to show one.
