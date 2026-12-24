# Cursors of others

An agent that works in the level has a cursor like a person. You see where it is, and it can ask where you are.

- **An arrow with a name** in every view, also in 3D. Its tip is the place in the level, and it is as large far away as nearby. A star in the tag means that it is an agent. Small squares, such as the one the block tool draws, are always your own, and an agent's name makes room for them.
- **It goes to the work by itself**: to the middle of what an agent creates, changes, selects or asks about by name. It glides there in 0.3 seconds. When there are many changes at once it goes to the newest one. It fades after 20 seconds without work.
- **What it changed glows** in its colour for a moment.
- **Colours** are chosen so that nobody looks like your own selection or like what you are building, also after you change the theme.

The names are at the right end of the line at the top. Click them to follow an agent in the 3D view, or to hide all of this. Following stops as soon as you move that camera. An agent cannot turn it on.

None of this is in the level file or in the undo history, and it does not mark the level as changed. The cursors of people who joined a [shared level](multiplayer.md) are not shown yet.

## For agents

`level-point` shows a place on purpose, with a few words beside the cursor if you like:

```
level-point counter --note "stairs here?"
level-point --at 3 --at 0 --at 2
```

`level` says where the person points and looks, for "make this one higher": `Pointed at crate, 1.2 0 1 (y is unknown) in the top view 2 s ago.` In a flat view nobody can tell the third number.

An agent is called what its program calls itself: in the MCP handshake, in the request, or else in the `User-Agent` header. Names are cut at 40 characters and lose control characters. The second one with the same name is "claude 2". A program that sends a request without repeating its `Mcp-Session-Id` is only known by its name, so two of those with one name are one agent to Fluint.

## For modules

Everything is plain data in `Fluint.Layer`, without events:

| Part | Has |
|---|---|
| `LevelSession.Work` | where this user points, since when, their note, and what they changed last. `Version` is another number after every change |
| `MapState.Others` | whether the views show others, and whom the 3D view follows |

`ILevelEditor` fills in the work of agents after every edit, so an operation in a module of yours needs nothing for it. A command calls `Session.Work.PointAt(place)` when it is about a place.
