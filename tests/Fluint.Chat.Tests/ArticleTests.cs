//
// ArticleTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Chat;
using Xunit;

namespace Fluint.Chat.Tests;

public class ArticleTests
{
    [Fact]
    public async Task TheAgentOfTheArticleBuildsATower()
    {
        using var program = new Program(services: services => services.AddModule(typeof(TowerAgent)));
        var chat = program.Do(() => program.Chats.Start("Tower"));
        var answer = program.Send("3", chat);
        await program.Finished(answer);
        Assert.Null(program.Failure(answer));
        Assert.Equal("Floor 1. Floor 2. Floor 3. ", program.Text(answer));
        Assert.Equal(["floor 1", "floor 2", "floor 3"], program.Names());
        Assert.Equal(["Floor 1", "Floor 2", "Floor 3"], program.Below<LevelChange>(answer).Select(change => change.Label));

        program.Do(() => program.Chats.Undo(answer));
        Assert.Empty(program.Names());

        answer = program.Send("high", chat);
        await program.Finished(answer);
        Assert.Equal("Write how many floors the tower should have, from 1 to 50.", program.Failure(answer));
    }

    [Fact]
    public void TheArticleHasThisAgent()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Fluint.sln")))
        {
            root = root.Parent!;
        }

        var sample = File.ReadAllText(Path.Combine(root.FullName, "tests/Fluint.Chat.Tests/SampleAgent.cs"));
        Assert.Contains(sample[sample.IndexOf("public sealed class", StringComparison.Ordinal)..].Trim(),
            File.ReadAllText(Path.Combine(root.FullName, "docs/articles/chat.md")));
    }
}
