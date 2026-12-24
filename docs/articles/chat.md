# Chatting with an AI agent

In the panel **Chat** you write what should be built, and an AI agent does it in the level that is open. It works beside you, and everything it changes can be taken back without touching what you did since.

## Try it

1. Open the tab **Chat** beside Details. With a layout of your own, type `panel-open chat` in the console.
2. The first time, Claude asks for an API key. Create one at platform.claude.com and paste it into the field. It shows dots, and Fluint keeps the key in the keychain of your Mac. Anthropic bills what you use to that account.
3. Select something if the message is about it. The line **With: …** above the field says what goes along; untick it to leave it out for one message.
4. Write, and press Enter. Where you are looking goes along too, so "here" means something.

For a short question the [Commander](commander.md) is quicker: Cmd+K, write, Cmd+Enter. It is the same chat.

Below an answer is a card for every change. **Show** selects what was changed and moves the views there. **Undo** takes back only that change, **Undo all of this answer** everything the answer did. **Stop** and the cost of the chat are always at the bottom.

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
      ├─ ToolCall                                   a command it ran
      └─ LevelChange(Step)                          an undo step it made
```

An agent belongs to a player and never has more rights than they have, in a [shared level](multiplayer.md) too. Its commands go the same way as those of an agent that is connected over MCP: the same rights, the same refusal of Dangerous commands, the same question to the person before the code of a module runs.

**Threads.** Answers are written on other threads. The components change on the main thread only, once per frame at most, while `ChatWorld.Gate` is held. (Without a window there is no main thread; then the gate alone keeps order.) Whoever reads them from another thread takes the gate for a moment. `IAnswer` can be used from any thread.

**Files.** Each chat is a text file in the folder `chats/` of the project, which Git can show line by line. It is saved twice a second while an answer is written, so a crash loses half a second at most. Everybody who has the project can read all chats, so do not write anything into one that is not for them. The name in a chat is the user name of the computer. Undo of an answer is not possible any more after Fluint was closed, because the history of a level is not saved.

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
| `Before` | the earlier messages, with the commands that were run for them |
| `Model` | what the person chose of your `Models` |
| `Commands` | the commands you may run, with the JSON Schema of their arguments |
| `Write(text)` | adds to the answer |
| `Run(command, input)` | runs a command and returns its result as text. The only way to see or change the level |
| `Spent(dollars)` | adds to the cost. Call it as soon as something is paid |

Rules:

1. **Pass `stop` on** to everything that waits. It is cancelled when the person presses Stop and when your module is replaced. After two seconds the chat goes on without you, and what you write then is ignored.
2. **Throw `ChatException`** with a sentence for the person when you cannot answer. Any other exception is shown as "… failed" with its message.
3. **Never put a key into a text**, also not into an exception. If you need one, return a `ChatKey` from `Key`: the panel asks for it, and you read it with `ISecrets.Read`.
4. **Keep nothing between two answers.** What you need is in `Before`. See also the [rules for a module that can be swapped](module-hot-swap.md#rules-for-a-swappable-module).
