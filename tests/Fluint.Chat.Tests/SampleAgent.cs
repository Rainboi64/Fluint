//
// SampleAgent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Chat;

namespace Fluint.Chat.Tests;

/// <summary>The example of docs/articles/chat.md. A test checks that the two are the same, and that it works.</summary>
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
