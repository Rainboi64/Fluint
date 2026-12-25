//
// PanelTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Chat;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Secrets;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Chat.Tests;

public sealed class PanelTests : IDisposable
{
    private readonly Program _program;
    private readonly KeyStore _store = new();

    public PanelTests()
    {
        _program = new Program(services: services =>
        {
            services.AddInstance<ISecrets>(new Secrets.Secrets(_store, null));
        });
        Use("model", "Fake: small");
    }

    public void Dispose()
    {
        _program.Dispose();
    }

    [Fact]
    public async Task APersonSendsAMessage_AndSeesWhatItDidAndCost()
    {
        _program.Edit("""{"op":"create_box","name":"wall","min":[0,0,0],"max":[1,1,1]}""");
        Select("wall");
        _program.Script.Answer = async (answer, _) =>
        {
            answer.Write("I made two.");
            answer.Spent(0.125m);
            await answer.Run("level-edit", AnswerTests.Box("b"));
            await answer.Run("level-edit", AnswerTests.Box("c"));
        };
        Assert.Contains("With: wall", Look().All);
        Use("message", "Copy it");
        await Answered();

        var seen = Look();
        Assert.Contains("Ann\nWith: wall\nCopy it", seen.All);
        Assert.Contains("I made two.", seen.All);
        Assert.Contains("Ran level-edit ×2", seen.All);
        Assert.Contains("Changed: b", seen.All);
        Assert.Contains("$0.125 in this chat", seen.All);
        Assert.Equal("", seen.Seen.Single(control => control.Id == "message").Text);

        // Show selects it and moves the views.
        _program.Do(() => _program.Workspace.Map.IsOpen = true);
        var before = _program.Do(() => _program.Person.Cameras.Count);
        Use(seen.Seen.First(control => control.Text == "Show").Id!);
        Assert.Equal(["b"], _program.Do(() => _program.Person.SelectedObjects().Select(_program.Level.NameOf).ToArray()));
        Assert.True(_program.Do(() => _program.Person.Cameras.Count) > before);

        Use(seen.Seen.First(control => control.Text == "Undo").Id!);
        Assert.Equal(["c", "wall"], _program.Names());
        Assert.Contains("Taken back", Look().All);
    }

    [Fact]
    public async Task TheSelectionCanBeLeftOut_ForOneMessage()
    {
        _program.Edit("""{"op":"create_box","name":"wall","min":[0,0,0],"max":[1,1,1]}""");
        Select("wall");
        Use("selection");
        Use("message", "Without");
        await Answered();
        Use("message", "With");
        await Answered();
        Assert.Equal([0, 1], _program.Script.Answers.Select(answer => answer.Attached.Count));
    }

    [Fact]
    public async Task StopIsAlwaysThere_AndOnlyWorksWhileThereIsAnAnswer()
    {
        Assert.False(Look().Seen.Single(control => control.Id == "stop").IsEnabled);
        _program.Script.Answer = (_, stop) => Task.Delay(Timeout.Infinite, stop);
        Use("message", "Wait");
        Assert.Contains("Answering…", Look().All);

        // What is written in the meantime is kept, not sent and not lost.
        Use("message", "Next");
        Assert.Equal("Next", Look().Seen.Single(control => control.Id == "message").Text);
        Use("stop");
        await Answered();
        Assert.Contains("Stopped.", Look().All);
        Assert.Single(_program.Script.Answers);
    }

    [Fact]
    public async Task WhatIsBeingWrittenIsSeen_WithHowMuchThereIs()
    {
        const string unfinished = """{"label":"Colosseum seats","operations":[{"op":"create_box","name":"a","min":[0,0,0],"max":[1,1,1]},{"op":""";
        _program.Script.Answer = async (answer, stop) =>
        {
            answer.Draft("level-edit").Write(unfinished);
            await Task.Delay(Timeout.Infinite, stop);
        };
        Use("message", "Build it");
        await Program.Until(() => Look().All.Contains("Colosseum seats, 1 so far"));
        Assert.DoesNotContain("Ran level-edit", Look().All);
        Use("stop");
        await Answered();
        Assert.DoesNotContain("so far", Look().All);
    }

    [Fact]
    public void ItAsksForAKeyOnce_AndNeverShowsIt()
    {
        const string key = "typed-key-0987654321";
        Use("model", "Claude: claude-opus-5-6");
        var seen = Look();
        Assert.Contains("Claude needs a key.", seen.All);

        // Without one nothing is sent, and the message is not lost.
        Use("message", "Hello");
        Assert.Equal("Hello", Look().Seen.Single(control => control.Id == "message").Text);

        Use("key", "short");
        Assert.Contains("does not look like a key", Look().All);
        Use("key", key);
        Assert.Equal(key, _store.Read("claude.api-key"));
        seen = Look();
        Assert.DoesNotContain("needs a key", seen.All);
        Assert.DoesNotContain(seen.Seen, control => control.Id == "key");
        Assert.DoesNotContain(key, seen.All);

        Use("change_key");
        Assert.Contains(Look().Seen, control => control.Id == "key");
        Use("remove_key");
        Assert.False(_store.Has("claude.api-key"));
    }

    [Fact]
    public async Task ChatsOfOthersCanOnlyBeRead_AndANewOneLeavesTheOldOne()
    {
        Use("message", "First");
        await Answered();
        Use("new");
        Assert.DoesNotContain("First", string.Join('\n', Look().Seen.Where(control => control.Id == null).Select(control => control.Text)));
        Use("message", "Second");
        await Answered();
        Use("chat", "First");
        Assert.Contains("First", Look().All);

        _program.Do(() => _program.Workspace.Map.User = "Bob");
        Use("chat", "Ann: First");
        var seen = Look();
        Assert.Contains("somebody else's chat", seen.All);
        Assert.DoesNotContain(seen.Seen, control => control.Id == "message");
    }

    [Fact]
    public async Task EveryControlIsForThePersonOnly()
    {
        _program.Script.Answer = async (answer, _) =>
        {
            await answer.Run("level-edit", AnswerTests.Box("b"));
            await answer.Run("level-edit", AnswerTests.Box("c"));
        };
        Use("message", "Build");
        await Answered();
        Select("b");
        var controls = Look().Seen.Where(control => control.Id != null).ToList();
        Assert.True(controls.Count >= 10, string.Join(", ", controls));
        Assert.All(controls, control => Assert.True(control.IsPersonOnly, control.Id));
    }

    [Fact]
    public async Task ProblemsArePlainText()
    {
        _program.Script.Answer = (_, _) => throw new InvalidOperationException("the wire is cut");
        Use("message", "Hello");
        await Answered();
        Assert.Contains("Fake failed: the wire is cut", Look().All);
    }

    private void Select(string name)
    {
        _program.Do(() => _program.Person.Selection = LevelSelection.Of(_program.Level.IdOf(_program.Level.FindByName(name)[0])));
    }

    private FakeUi Look()
    {
        return Draw(new FakeUi());
    }

    private void Use(string control, string? value = null)
    {
        Assert.True(Draw(new FakeUi(control, value)).IsUsed, $"There is no {control} to use.");
    }

    // Without the gate, like in the window.
    private FakeUi Draw(FakeUi ui)
    {
        return _program.Dispatcher.Invoke(() =>
        {
            _program.Packet.GetInstances<IEditorPanel>().Single(panel => panel.Id == "chat").Draw(ui);
            return ui;
        });
    }

    private Task Answered()
    {
        return Program.Until(() => _program.Do(() => _program.World.Agents().All(chat => _program.World.AnswerOf(chat).IsNone)));
    }
}
