# Chatting with an AI agent

In the panel **Chat** you write what should be built, and an AI agent does it in the level that is open. It works beside you, and everything it changes can be taken back without touching what you did since.

## Try it

1. Press Cmd+5. **Chat** is at the right, below Details when that is open. While you type it has the whole side.
2. The first time, Claude asks for an API key. Create one at platform.claude.com and paste it into the field. It shows dots, and Fluint keeps the key in the keychain of your Mac. Anthropic bills what you use to that account.
3. Select something if the message is about it. The line **With: …** above the field says what goes along; untick it to leave it out for one message.
4. Write, and press Enter. Where you are looking goes along too, so "here" means something.

For a short question the [Commander](commander.md) is quicker: Cmd+K, write, Cmd+Enter. It is the same chat.

Below an answer is a row for every change. **Show** selects what was changed and moves the views there. **Undo** takes back only that change, **Undo all of this answer** everything the answer did. **Stop** and the cost of the chat are always at the bottom.

## You see it while it is written

An agent needs much longer to write a `level-edit` than Fluint needs to do it. So every operation is shown as soon as it is complete:

- **In the views** what is new appears object by object in the colour of the agent, see-through, and its [cursor](cursors.md) goes from one to the next. What it changes, moves or deletes keeps its picture and gets a line in that colour. When the call has come, the real things take the place of the preview in the same picture.
- **In the chat** a line says what is being written and how much there is of it: "Red roof, 3 so far".

It is only a picture. Nothing of it is in the level, in the file, in anybody's undo history or on the screen of others in a [shared level](multiplayer.md) until the call has come, and a call is still done as a whole or not at all. When it fails, or when you press **Stop**, the preview is gone. An operation that does not work in the preview is left out there; the call itself then says what is wrong. `make_prefab` is never shown before, because it writes a file.

This works for Claude with a key and for the installed Claude Code. **It cannot work for an agent in a terminal that is connected over MCP**: Fluint only gets its calls when they are finished. Fluint asks such an agent to build in small steps, the rough shape first and one part for each call, and that is all it can do there.

The same works from the console:

| Command | Does | For agents |
|---|---|---|
| `chat-list` | the chats, agents and models | yes |
| `chat-read` | the messages of a chat, what was done and what it cost | yes |
| `chat-send` | sends a message | never |
| `chat-stop` | stops the answer | never |
| `chat-use` | chooses the agent and the model | never |
| `chat-undo` | takes back what an answer changed | never |
| `secret-remove` | forgets a key, such as `claude.api-key` | never |

"Never" is checked in the module itself, so an agent cannot start another agent or answer itself in a circle.

## What is where

Players, agents and messages are entities with components, in an ECS world of their own: `LevelWorkspace.Chats`. They are never in the level.

```
Player
└─ Agent, Model, StopRequested                      one chat
   ├─ Message, Author, Attached, LookingAt          what a person wrote, and what they saw
   └─ Message, Author, Answering, Cost, Failed      the answer
      ├─ ToolCall, Writing                          a command it ran, or is still writing
      └─ LevelChange(Step)                          an undo step it made
```

An agent belongs to a player and never has more rights than they have, in a [shared level](multiplayer.md) too. Its commands go the same way as those of an agent that is connected over MCP: the same rights, the same refusal of Dangerous commands, the same question to the person before the code of a module runs.

**Threads.** Answers are written on other threads. The components change on the main thread only, once per frame at most, while `ChatWorld.Gate` is held. (Without a window there is no main thread; then the gate alone keeps order.) Whoever reads them from another thread takes the gate for a moment. `IAnswer` can be used from any thread.

**Files.** Each chat is a text file in the folder `chats/` of the project, which Git can show line by line. It is saved twice a second while an answer is written, so a crash loses half a second at most. Everybody who has the project can read all chats, so do not write anything into one that is not for them. The name in a chat is the user name of the computer. Undo of an answer is not possible any more after Fluint was closed, because the history of a level is not saved.

## Answer with the Claude Code on this computer

If you use Claude Code, Fluint can run it for you: you write in the chat, and there is no terminal and no key. It is off until you switch it on.

1. Sign in to Claude Code once, by running `claude` in a terminal.
2. Start Fluint with `--mcp`, and type `chat-claude-code on` in its console.
3. Choose **Installed Claude Code** under **Answers**, or press **New** and write: as long as Claude has no key, a new chat uses it by itself.

- **Tools.** It gets the commands of Fluint that agents may use, and nothing else: no shell, no files, no web, no other MCP servers and none of your own settings, hooks or plugins. A rule that your organisation has set for Claude Code still holds.
- **Sign-in.** Fluint runs the program as you installed it. It never sees, asks for or keeps your sign-in. What you use counts for your own account, so Fluint shows no cost.
- **Access.** For each answer Fluint makes a token of its own, which is worth nothing any more when the answer is over or stopped.
- **Programs.** It is looked for on the `PATH` and in the usual folders. Another place goes into `Program` in `configs/Chat/ClaudeCodeConfiguration.json`.

This is meant for your own use on your own computer. Before you give others a Fluint with this switched on, read [what Anthropic allows](https://code.claude.com/docs/en/legal-and-compliance). Fluint is not made by Anthropic.

## Answer with an agent of your own

An agent that you already run, and that is connected to Fluint over MCP, can answer in the chat. It needs no key in Fluint: Fluint starts no program, signs in nowhere and changes no settings of the agent. The module is `Fluint.Chat.Connected`.

1. Start Fluint with `--mcp`, and connect your agent once with `tools/fluint-mcp.py`.
2. Start the agent in a terminal and tell it to answer the chat. For Claude Code, for example:

   ```
   claude "answer the chat in Fluint"
   ```

   It asks you before it uses a tool of Fluint for the first time. For an agent that needs more words:

   > Answer the chat in Fluint until I tell you to stop. Call chat-wait for the next message, do what it asks with the tools of Fluint, say briefly what you did with chat-answer, and call chat-wait again.
3. Write in the panel or in the [Commander](commander.md). As long as Claude has no key, an agent that waits is chosen by itself. Otherwise choose **Connected agent** under **Answers**.

The panel shows the name of the agent that waits, or the line to start one. What the agent changes while it answers has the same cards with **Show** and **Undo**. After **Stop**, its next command is refused and tells it why. When several agents wait, the one that has waited longest gets the message. When the agent is closed, or does nothing for five minutes, the answer ends and says so. Fluint does not know what such an agent costs.

| Command | Does | For agents |
|---|---|---|
| `chat-wait` | waits up to two minutes for a message, and returns it with the selection, the open level and where you look and point | only |
| `chat-answer` | adds a piece to the answer, or ends it with `done` | only |

An agent only gets messages that a person wrote. It cannot send one, and an agent that answers inside the chat, such as Claude with a key, cannot use these commands.

## Keys

`ISecrets` keeps them, in the keychain on macOS. On other systems it says that this is not possible yet. A module reads a key with `Read` when it needs it. A person types it into `ui.Secret`, and there is no command that sets or shows one. Agents are refused everything.

Every text that gets into a chat goes through `ISecrets.Hide` first, which puts dots in the place of keys that were used since Fluint started. A message that has such a key in it is not sent.

## Claude

`Fluint.Chat.Claude` asks Claude over the API of Anthropic. It uses only the key you typed: none from the environment, and no installed Claude Code or subscription. It offers Claude every command that agents may use. The address is in `configs/ClaudeConfiguration.json` and has to be `https`, or on this computer for a test. It follows no redirect, because the key would go along.

The cost is calculated from the tokens that the API reports, with the prices in `Prices.cs`. When Anthropic changes a price, that file has to change too. An answer that was stopped can cost a little more than is shown: the API reports the last tokens at the end, which then never comes.

## Write an agent of your own

An agent is a module with one class. Fluint calls `Answer` once for every message, and finds the module by itself. This one needs no AI:

```csharp
public sealed class TowerAgent : IChatAgent
{
    public string Name => "Tower";

    public async Task Answer(IAnswer answer, CancellationToken stop)
    {
        if (!int.TryParse(answer.Question, out var floors) || floors is < 1 or > 50)
        {
            throw new ChatException("Write how many floors the tower should have, from 1 to 50.");
        }

        for (var i = 1; i <= floors; i++)
        {
            answer.Write($"Floor {i}. ");
            var result = await answer.Run("level-edit", $$"""
                {
                    "label": "Floor {{i}}",
                    "operations": { "op": "create_box", "name": "floor {{i}}", "min": [0, {{i * 3 - 3}}, 0], "max": [6, {{i * 3 - 1}}, 6] }
                }
                """);
            if (result.StartsWith(ChatWorld.FailedPrefix))
            {
                throw new ChatException($"Floor {i} could not be built. {result}");
            }

            await Task.Delay(100, stop);
        }
    }
}
```

`IAnswer` is all it gets:

| | |
|---|---|
| `Question`, `Attached` | the message, and the objects that were selected |
| `Caller` | in whose name your commands run, for a program that you invite with `ICommandServer.Invite` |
| `Before` | the earlier messages, with the commands that were run for them |
| `Model` | what the person chose of your `Models` |
| `Commands` | the commands you may run, with the JSON Schema of their arguments |
| `Write(text)` | adds to the answer |
| `Draft(command)` | says that you begin to write a command. Pass the text to `Write` as it comes, then call `Run`; dispose it when there will be no call |
| `Run(command, input)` | runs a command and returns its result as text. The only way to see or change the level |
| `Include(caller, command, input, run)` | runs a command that somebody else asked for as a part of this answer |
| `Spent(dollars)` | adds to the cost. Call it as soon as something is paid |

Rules:

1. **Pass `stop` on** to everything that waits. It is cancelled when the person presses Stop and when your module is replaced. After two seconds the chat goes on without you, and what you write then is ignored.
2. **Throw `ChatException`** with a sentence for the person when you cannot answer. Any other exception is shown as "… failed" with its message.
3. **Never put a key into a text**, also not into an exception. If you need one, return a `ChatKey` from `Key`: the panel asks for it, and you read it with `ISecrets.Read`.
4. **Say in `State`** whether somebody is there, if your agent is not always. The chat then sends nothing into the void.
5. **Use `Draft` when your input comes piece by piece**, as from a language model. Leave it out when you have it at once.
6. **Keep nothing between two answers.** What you need is in `Before`. See also the [rules for a module that can be swapped](module-hot-swap.md#rules-for-a-swappable-module).

## Show a command of your own while it is written

A module can do for its commands what Fluint does for `level-edit`: a class that implements `ICommandPreview` and names the `Command`. The chat knows nothing of levels, and a preview nothing of agents.

- `Show(draft)` is called on the main thread, once per frame while there is news. `draft.Input` reads JSON that has no end yet: `ItemsOf("operations")` are the elements that are complete. Return true when there is more to show than you had time for.
- `End(draft)` is called when the call has come, in the same step in which it is done, or when it will not come. Take everything away that you have shown.
- Keep what you show in the state it belongs to and not in your class, so that it survives when your module is replaced. For levels that is `LevelSession.Preview`: a copy of the level on which anything can be tried out.
