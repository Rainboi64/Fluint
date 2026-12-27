# Views

A view is a place of the window that shows the level. There can be as many as you like, each with its own **direction**, its own
**camera** and its own [look](view-looks.md). Two 3D views, or two Front views with a different zoom, are nothing special. Fluint begins with four:
Top, 3D, Front and Left.

| | |
|---|---|
| Turn a view | click its name in the corner and choose, or type the letter: **3** 3D, **T**op, **F**ront, **L**eft, **R**ight, **B**ack, **D** bottom. It goes on showing the same place |
| The same without a click | **Q V** and the letter, over the view. **Q V V** goes back to the direction before, see [The wheel](wheel.md#the-view) |
| Look along an axis | click x, y or z in the lower corner. Once more looks from the other side, and the dot where they meet goes back to 3D |
| Put something else there | **Another panel**, in the menu behind the small arrow in the corner, or a right click there. A panel has this menu too: on its tab, or on the short line that appears at its top while the mouse is there |
| Change its look | the second button in the corner, or **Q L** and a letter |
| See inside | **C** cuts the view open, see [Cutting a view open](view-looks.md#cutting-a-view-open) |
| Another view | **Split right** or **Split below**. The new half begins with what the old one shows |
| Close it | **Close**. One place always stays |
| Move around in it | see [Moving around in a level](moving-around.md) |
| One for a moment | **Space**, or **Q V W**. The same again brings all back |
| As in the beginning | **Back to four views** in the menu, or **Q V 4**. Panels outside of the views stay where they are |
| Sizes and places | drag the line between two, a tab, or the short line at the top of a place |

Selection, tool, grid and what you are making belong to all views together: a block that you draw in one is seen in all others while you
draw. A 3D view stays a 3D view, also when it looks straight along an axis.

Which views there are, their directions, looks, cuts and cameras are part of your layout, and of a workspace that you save. A view remembers
where it was in the last eight levels. Undo of the layout brings back a view that was closed or turned, but does not move cameras.

A view costs time only when something in it changes. Otherwise its last picture is shown.

## The view that a level opens with

A level opens where you were in it last. A level can also bring a view of its own: turn the 3D view until it is right, choose its look, and press **View → The level opens with this view**. It is saved with the level, so everybody who opens it sees
the same first picture. Undo takes it back, and the same entry takes it away while the 3D view shows exactly that.

Only the 3D view changes, and only when the level is opened. From then on you go wherever you like. When you choose another look, that one is yours again, and the look of the level is over until it is opened the next time.
The flat views stay as you have them.

An agent does the same with `level-edit`. What is left out stays as it is, and `"view": false` takes it away:

```json
{"op": "set_opening_view", "position": [14.5, 7.5, 18.5], "target": [4.6, 1.9, 3.6], "look": "materials"}
```

In the file it is a setting of the level, `fluint.opening_view`, on a line of its own.

## For agents

Every view has a number, which stays when it is turned. `map` lists them:

| Command | Access | |
|---|---|---|
| `map` | Read | the views with number, direction, place and camera, and what the person is doing |
| `map-camera <view>` | Write | moves the camera of one view |
| `map-walk [mode] [--view <view>]` | Write | lets the person [walk](moving-around.md#walking) through a 3D view: `Flying`, `OnFoot` or `Off` |
| `map-follow [object] [--view <view>]` | Write | lets a view [go along](moving-around.md#going-along) with something while the level plays, or ends it |
| `map-frame [objects] [--view <view>]` | Write | shows objects in one view or in all |
| `map-screenshot [--view <view>]` | Write | a picture of what is on the screen |
| `map-look [view] [look] [--hidden]` | Write | how a view draws the level, and whether Lines shows hidden edges; alone it lists all looks |
| `map-cut [view] [across] [at] [--flip]` | Write | cuts a view open with a plane, moves the plane, or makes the view whole again with `off`; alone it says where the views are cut |
| `map-layout <views>` | Write | one view alone for a while, or `all` |

A view is named by its number (`5`) or its direction (`front`, `3d`). With two of the same direction, the direction means the one that
was used last. `side`, as Left was called before, still works. Open, turn, divide and close views with the commands for
[panels](panels.md#workspaces): `panel-split 2 right 3d`, `panel-show 5 back`, `panel-close 5`. The person can take each of them back.

## For modules

`MapState.Views` has the views that are open, by id. A tool gets the `MapView` that the mouse is in and does not have to know how many
there are: use `MapView.Id` to tell views apart, and `MapView.Direction`, `Right` and `Up` for everything about axes. A drag that starts
in one view and goes on over another stays with the one it began in.

`MapView.Section` is the plane at which a view is cut, or null. A tool that looks for things with the pickers of the editor finds only what is
left. `MapViewInfo.Section` and `ShowsHidden` are what the person has chosen.

`LevelView` is only a direction. Its names, also those from earlier versions, are in `LevelViews`.

The [panel](panels.md#every-place-can-show-anything) `map.view` is open once per view. `MapViews.PanelOf(LevelView.Front)` is the name for a
layout that a module brings: `map.view:front`.
