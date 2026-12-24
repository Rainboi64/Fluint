# Building a level together

Somebody shares a level from their own Fluint, and others join it. Everybody sees every change while it happens. For now this works between programs **on one computer** only; [what is missing](#before-it-may-leave-this-computer) for more is listed below.

## Try it

In the first Fluint, with a level open:

```
share-host
The level is shared. Others join with: share-join 127.0.0.1:47123/K7QF2-9XHBD
```

In the second, start with what the first one printed:

```
share-join 127.0.0.1:47123/K7QF2-9XHBD --name Ann
```

Ann can look now. The first person lets her build:

```
share-people
1  hana (you): can build, agents can build
2  Ann: can look, agents can look
share-allow 2 build
```

| Command | Does | For agents |
|---|---|---|
| `share-host` | shares the current level and shows the invitation; `--port`, `--name` | never |
| `share-join` | joins and opens the level | only when the person allows the command |
| `share-leave` | leaves; for the host: stops sharing | only when the person allows the command |
| `share-people` | who is here, their rights, what they hold, the latest messages. Shows the invitation to the person who hosts | yes, without the invitation |
| `share-allow <number> look\|build` | changes what somebody may do; `--agents` changes it for their agents | never |
| `share-copies true\|false` | whether guests may keep a copy | never |
| `share-remove <number>` | removes somebody and changes the invitation | never |

"Never" is checked in the module itself. Putting the command on an agent's list of allowed commands does not change it, and neither does clicking with scripted input.

`Fluint.SDK`, the console program, can host and join too.

## The rules

- **Everybody joins with the right to look.** The host changes that for each person at any time. A person's agents have a switch of their own, and never may do more than the person. They are called "Ann's agent".
- **Who drags an object holds it** until they let go. Nobody else can change it meanwhile, and is told who has it. Selecting holds nothing. A held group holds everything in it. The person and their agent are two different users here.
- **Everybody sees where the others are**: [their cursors](cursors.md#in-a-shared-level), and what they hold.
- **Holds end** when the drag ends, when the connection does, when the right to build is taken away, and for agents after 30 seconds without a movement.
- **Undo is personal.** It takes back only what is still as its user left it, also when somebody else's change is on its way at that moment.
- **Guests send changes to objects and nothing else.** There is no message for running a command, naming a file or loading a module.
- **A guest keeps nothing**, unless the host allows copies: they cannot save, export or make a prefab of it, and it closes when they leave. When the connection breaks it stays open as a picture, and cannot be edited.

## Prefabs

What travels is the link to a prefab ([copies are links](prefabs.md)) and never the file. Everybody sees what is in **their own** project:

- Without the file, a block stands in the place of the copy, and the problem says `Your project has no "prefabs/door.prefab". Copies of it are shown as a block until the file is there.` Put the file there, and the copy appears by itself.
- Moving, turning, scaling, holding, duplicating and deleting such a copy works for everybody. `place_copy` and `detach_copy` need what is inside, so they ask for the file first.
- With another file under the same name, somebody sees another door, and nobody is told. If they detach it, what they saw becomes part of the level for all.
- `make_prefab` writes the file into the project of whoever does it, and says that the others see a block until they have it too. A guest needs the right to keep copies for it.

The simplest way to have the same files is the same Git repository.

## How it works

### Order

The host's program is the only one that decides. It gives every change, its own and everybody else's, the next number, and sends them to all in that order. A guest who has applied change 512 has exactly the level the host had after change 512.

### Seeing the own change at once

A guest does not wait for the host. It keeps two things:

1. the level as the host has confirmed it, and
2. the list of its own requests that are not answered yet.

On screen is the first with the second on top. When a message arrives, only the objects it names are put together again from these two. An accepted request moves from the list into the confirmed level; a refused one is just dropped, and the object is back where it belongs. When the list is empty, the screen *is* the confirmed level. There is no merging that could go wrong, so differences cannot stay.

### Two changes at the same moment

Every request says for each component what the guest saw before (a fingerprint of the value). The host accepts it only when that is still what is there. So **the first change to arrive wins**, and the second is refused with the name of the one who was faster. This one check also keeps undo honest: an undo is a request like any other. Changes to different components of one object, such as its place and its shape, do not get in each other's way.

A request is accepted completely or not at all. A drag is one step for the person, so when one part is refused the rest of the drag is too. What was accepted before that stays, and can be undone.

### Holds

A tool says what it is about to drag:

```csharp
editor.Begin(session, "move", session.Selection.Objects); // Throws "crate is being moved by Ann."
// ... every frame: Rollback(session, keepOpen: true) and the operation again ...
editor.Commit(session);
```

The program checks the hold at once, and the host checks it again. When two people grab the same object at the same moment, the host lets the first have it and the other's drag ends with a message.

### Reading too slowly, coming back

A guest who reads too slowly does not get a longer and longer queue. Beyond 8 MB or 2000 changes the host drops what is waiting and sends the whole level when there is room again. The guest's own unanswered requests stay on top of it.

When the connection is lost, the unanswered changes are listed by name in the message (`These changes of yours were not confirmed and may be missing at the host: translate (crate)`). Joining again brings a new copy in place of the old level, with the right to look.

### For whoever draws it

`LevelDocument.Sharing` is null while a level is not shared. Otherwise it has everything a list of people or a view needs, and one number to compare per frame:

```csharp
if (document.Sharing is { } sharing && sharing.Version != _seen)
{
    _seen = sharing.Version;
    foreach (var person in sharing.People)
    {
        // person.Name, person.Color, person.Access, person.Presence.Selected, person.Presence.Camera ...
    }

    // sharing.WorkOf(person.Number, isAgent): where they point and what they just changed

    foreach (var hold in sharing.Holds.Values)
    {
        // hold.Object is held by sharing.NameOf(hold)
    }
}
```

There are no events, because a subscription would keep a module in memory after it was replaced. When the multiplayer or the network module is replaced, everybody gets a goodbye with the reason, and the level has to be shared again.

### Parts

| Part | Does |
|---|---|
| `Fluint.Layer.Levels.LevelSharing` | people, rights, holds, messages; plain data on the document |
| `Fluint.Layer.Multiplayer.IMultiplayer` | host, join, leave, allow, remove |
| [`Fluint.Layer.Networking.INetworkTransport`](networking.md) | carries messages and knows nothing about levels; `Fluint.Networking.Loopback` is the one for this computer |
| `Fluint.Multiplayer` | the module: `HostSide`, `GuestSide`, the messages and their checks, the commands |
| `ILevelEditor` | asks `LevelSharing` before every edit and leaves what it did in its `Outbox` |

Whatever writes a level or a part of it to a file calls `LevelSharing.RequireSave` first. `ILevelDocuments.Save`, `ILevelExport` and `make_prefab` do, and everything else goes through these: the commands, the menus and the agents. Pictures of a level are not asked about.

## What can go wrong

### What a hostile guest is stopped from

| Attempt | What happens |
|---|---|
| guessing the code | 32¹⁰ possibilities, 5 wrong ones a minute for everybody together, compared in constant time |
| many connections, or silence | 8 may be waiting to say the code, for 5 seconds, with a message of at most 1 KB |
| garbage, half messages, huge lengths | the connection ends; memory is only taken for bytes that really arrived |
| sending a lot | 300 messages and 8 MB a second, then the reader waits; the host spends at most about 4 ms per frame, and at most half of the time on one guest who is expensive |
| not reading the answers | at most 8 MB wait, then a new copy; too many answers waiting end the connection |
| values that are not numbers, or absurd | refused: places beyond 10 000 km, broken rotations, shapes with missing corners, faces with over 256 corners, long texts |
| copies of prefabs with a path out of the project, to another kind of file, or with an absurd size | refused. The host reads only `.prefab` files inside its project, whatever a link says, and one that cannot be read is a block and never an error |
| so many or such heavy copies that others are no longer shown, or a prefab inside itself | the change is taken back; the reason does not name the host's files |
| pointers that are nowhere, from the future, with long or hidden text, or very many of them | such a value ends the connection; hidden characters are taken out; the others hear of it at most 10 times a second |
| ids of others | new objects need an id from the range the host gave them, or must be something they deleted themselves |
| filling the level | 100 000 objects in all, 128 MB of added text per guest |
| changing without the right, or what somebody holds | looked up by the host for every request |
| causing a fault in the host's program | the change is taken back and the connection ends |

### What a hostile guest can still do

- With the right to build: delete or change everything nobody holds, and hold up to 10 000 objects for as long as they like. Remove them. The host's undo does not bring back what a guest deleted, so **save before letting strangers build**.
- Make the level slow to draw with many complicated shapes within the limits.
- Find out whether the host's project has a prefab with a certain name and how heavy it is, by placing copies until there are too many.
- Keep a copy of whatever they saw. `share-copies` is a rule for honest programs.
- Write names, properties and notes beside a cursor that try to talk an AI agent of somebody else into something. To an agent, text in a level is text by a stranger.
- Choose a name that looks like another one, with letters from another alphabet.
- Say that an agent's change was the person's.
- Without any right: any program on this computer can use up the 5 wrong codes per minute, so that nobody can join meanwhile.

## Before it may leave this computer

The transport that comes with Fluint listens on 127.0.0.1 and connects to nothing else. One that reaches further [must bring its own protection](networking.md#before-one-may-leave-this-computer), and sharing levels needs more on top of it:

1. **Encryption.** Everything is readable now, the code included.
2. **Knowing the host.** The guest sends the code to whoever answers. If the host has stopped and another program took its port, that program gets the code. The invitation should contain a fingerprint of the host's key, or both sides should prove that they know the code without sending it (a PAKE).
3. **Codes that hold against the whole world.** Limits per address and not only in total, codes that expire, and a question to the host before somebody is let in.
4. **Floods.** Limits for connections before any memory is spent on them, and a relay that does not make traffic larger.
5. **Losing the connection for a moment** is normal on the internet. Coming back should not cost the rights and the undo history.
6. **A decision by the person**, visible all the time: that the level can be reached from outside, and by whom.
7. **Longer delays.** All of this was measured on one computer. First-wins is harder on somebody who is always 200 ms late.

## Limits of this version

- The block tool rebuilds a new block while its sides are dragged. That is not a hold: somebody else could grab the block in between, and then the first change wins. A hold belongs to a drag that is open until the mouse is released, and these are finished steps that replace each other.
- Copies made by dragging with Alt are not held while they are dragged. Every movement makes new ones with new ids, so there is nothing that stays and could be held.
- Files are not sent, so everybody needs the prefabs themselves.
- An object whose owner loses the connection in the middle of a drag stays where it was last.
- While a shared level is or was open, the console program runs its commands one after the other.
