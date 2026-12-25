# Cursors of others

An agent that works in the level has a cursor like a person. You see where it is, and it can ask where you are.

- **An arrow with a name** in every view, also in 3D. Its tip is the place in the level, and it is as large far away as nearby. A star in the tag means that it is an agent. Small squares, such as the one the block tool draws, are always your own, and an agent's name makes room for them.
- **It goes to the work by itself**: to the middle of what an agent creates, changes, selects or asks about by name. It glides there in 0.3 seconds. When there are many changes at once it goes to the newest one. It fades after 20 seconds without work.
- **It is already there while the agent writes**: what a `level-edit` will make appears in its colour, and the cursor goes from one object to the next as if they were put there by hand. See [the chat](chat.md#you-see-it-while-it-is-written).
- **Your views never move by themselves.** When a cursor is out of sight, a small arrowhead in its colour at the border of the view shows the direction.
- **What it changed glows** in its colour for a moment.
- **Colours** are chosen so that nobody looks like your own selection or like what you are building, also after you change the theme.

The names are at the right end of the line at the top. Click them to follow an agent in the 3D view, or to hide all of this. Following stops as soon as you move that camera. An agent cannot turn it on.

None of this is in the level file or in the undo history, and it does not mark the level as changed.

## In a shared level

In a [shared level](multiplayer.md) everybody sees everybody: people and their agents, who are called "Ann's agent" and have Ann's colour and a star.

- The colour comes from the host, so Ann looks the same to all. Only where it would look like your own selection in your theme does she get another one. Your own agents make room for it.
- Who points in a flat view is shown in the views of that direction and of the one against it, such as Top and Bottom. Nobody can tell how deep they mean, so the 3D view doesn't show them. Agents, and people who point in the 3D view, are shown everywhere.
- What somebody is dragging has an outline in their colour until they let go. Nobody else can change it meanwhile.
- A person can be followed like an agent, while they point in the 3D view.
- What an agent is still writing is only seen in the program it works for. The others see its cursor, and the objects when the call has come.
- Pointers are sent at most ten times a second. Whoever leaves or loses the connection disappears for everybody.
- Somebody who has several agents shows the one that worked last.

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
| `LevelSession.Preview` | what this user is still writing: a copy of the level, and which objects would be others. Null most of the time |
| `LevelSharing.WorkOf` | the same for people and agents at another program; null for whoever is gone |
| `MapState.Others` | whether the views show others, and whom the 3D view follows |

`ILevelEditor` fills in the work of agents after every edit, so an operation in a module of yours needs nothing for it. A command calls `Session.Work.PointAt(place)` when it is about a place.
