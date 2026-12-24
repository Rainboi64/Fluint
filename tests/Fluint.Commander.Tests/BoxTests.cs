//
// BoxTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Approvals;
using Fluint.Layer.Chat;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Finding;
using Fluint.Layer.Levels;
using Fluint.Layer.Secrets;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Commander.Tests;

/// <summary>The box and the line below, used by a person who types and presses keys, and by an agent through commands.</summary>
public sealed class BoxTests : IDisposable
{
    private readonly Layout _layout = new();
    private readonly Program _program;
    private readonly Shelf _shelf = new() { Names = ["front wall", "back wall", "floor"] };
    private readonly KeyStore _store = new();

    public BoxTests()
    {
        _program = new Program(services: services =>
        {
            services.AddInstance(_shelf);
            services.AddInstance(Memory.New());
            services.AddInstance<ISecrets>(new Secrets.Secrets(_store, null));
            services.AddInstance(_layout.Contract);
            services.AddModule(typeof(ShelfSource));
            services.AddModule(typeof(OtherSource));
            services.AddModule(typeof(PaintRoom));
            services.AddModule(typeof(BurnHouse));
            services.AddModule(typeof(FallOver));
            services.AddModule(typeof(LockedAgent));
        });
    }

    public void Dispose()
    {
        _program.Dispose();
    }

    [Fact]
    public void EnterTakesTheFirst_AndArrowsAnotherOne()
    {
        Type("wall");
        var rows = Rows();
        Assert.Equal(["front wall", "back wall"], rows.Take(2).Select(row => row.Text).Order().Reverse());
        Press(SearchKey.Enter);
        Assert.False(Box.IsOpen);
        Assert.Equal(rows[0].Id, $"shelf/{Assert.Single(_shelf.Chosen).Id}");
        Assert.True(_shelf.Chosen.Single().Choice.By.IsAtScreen);

        Type("wall");
        rows = Rows();
        Press(SearchKey.Down);
        Press(SearchKey.Enter);
        Assert.Equal(rows[1].Id, $"shelf/{_shelf.Chosen.Last().Id}");
    }

    [Fact]
    public void TheMouseChoosesToo_AndTheEmptyBoxHasWhatWasUsedLast()
    {
        Type("floor");
        Use("shelf/floor");
        Assert.Equal("floor", Assert.Single(_shelf.Chosen).Id);
        Open();
        Assert.Contains("Used last", Settled().All);
        Assert.Contains(Rows(), row => row.Id == "shelf/floor");
        Assert.DoesNotContain(Rows(), row => row.Id == "ask");
    }

    [Fact]
    public async Task ACommandAsksForItsValuesOneAfterAnother()
    {
        Type("paint-room");
        Press(SearchKey.Enter);
        Assert.True(Box.IsOpen);
        Assert.Contains("Which one.", Look().All);
        Use("value.room", "kitchen");
        Press(SearchKey.Enter, "value.room");
        Assert.Contains("from 1 to 5", Look().All);

        // One that does not fit is said, and what is typed stays.
        Use("value.coats", "nine");
        Press(SearchKey.Enter, "value.coats");
        Assert.Contains("coats: ", Look().All);
        Use("value.coats", "9");
        Press(SearchKey.Enter, "value.coats");
        Assert.Empty(_shelf.Chosen);
        Use("value.coats", "2");
        Press(SearchKey.Enter, "value.coats");

        // The choices are rows, and going back is possible.
        Assert.Contains(Look().Seen, row => row.Id == "choice/dark");
        Press(SearchKey.Back, "value.shade");
        Assert.Equal("2", Look().Seen.Single(control => control.Id == "value.coats").Text);
        Press(SearchKey.Enter, "value.coats");
        Use("choice/dark");
        Assert.False(Box.IsOpen);
        await Told("Painted kitchen.");
        Assert.Equal("kitchen 2 Dark", Assert.Single(_shelf.Chosen).Id);
        Assert.True(_shelf.Chosen.Single().Choice.By.IsAtScreen);
    }

    [Theory]
    [InlineData("paint-room kitchen 2 light", "kitchen 2 Light")]
    [InlineData("paint-room \"living room\" 3 dark", "living room 3 Dark")]
    [InlineData("paint-room --shade=dark kitchen --coats 4 --note soon", "kitchen 4 Dark soon")]
    public async Task AWholeLineRunsAtOnce(string line, string expected)
    {
        Type(line);
        Press(SearchKey.Enter);
        Assert.False(Box.IsOpen);
        await Program.Until(() => !_shelf.Chosen.IsEmpty);
        Assert.Equal(expected, Assert.Single(_shelf.Chosen).Id);
    }

    [Fact]
    public async Task AWrongValueInALineIsAskedForAgain_AndTooManyAreRefused()
    {
        Type("paint-room kitchen 9 dark");
        Press(SearchKey.Enter);
        Assert.Equal("9", Look().Seen.Single(control => control.Id == "value.coats").Text);
        Use("value.coats", "3");
        Press(SearchKey.Enter, "value.coats");
        await Told("Painted kitchen.");

        Type("paint-room kitchen 3 dark soon and more");
        Press(SearchKey.Enter);
        Assert.True(Box.IsOpen);
        Assert.Single(_shelf.Chosen);
    }

    [Fact]
    public async Task WhatFailsIsInTheLine()
    {
        Type("paint-room cellar 1 dark");
        Press(SearchKey.Enter);
        await Told("The cellar is wet.");
        Assert.Equal(ThemeColor.Problem, Line.Place.Mark);
        Type("fall-over");
        Press(SearchKey.Enter);
        await Told("fall-over");
        Assert.NotNull(Line.Place.Fades);
    }

    [Fact]
    public async Task ADangerousCommandNeedsASecondEnter()
    {
        Type("burn-house");
        Press(SearchKey.Enter);
        Assert.Contains("cannot always be undone", Look().All);
        Assert.Empty(_shelf.Chosen);
        Press(SearchKey.Back, "confirm");
        Press(SearchKey.Enter);
        Press(SearchKey.Enter, "confirm");
        await Told("All gone.");
        Assert.Single(_shelf.Chosen);
    }

    [Fact]
    public async Task TheAgentIsAskedWithTheSelection_AndOnlyWhenThatIsChosen()
    {
        _program.Edit("""{"op":"create_box","name":"wall","min":[0,0,0],"max":[1,1,1]}""");
        var wall = _program.Do(() => _program.Level.IdOf(_program.Level.FindByName("wall")[0]));
        _program.Do(() => _program.Person.Selection = LevelSelection.Of(wall));
        Type("wall");
        Assert.Contains("Ask the agent: wall", Look().All);
        Assert.Empty(_program.Do(() => _program.World.Agents()));

        Press(SearchKey.CommandEnter);
        Assert.False(Box.IsOpen);
        await Answered();
        var answer = Assert.Single(_program.Script.Answers);
        Assert.Equal(("wall", wall), (answer.Text, Assert.Single(answer.Attached)));
        Assert.Contains("Hello.", LineNow().All);
        Assert.NotNull(Line.Place.Fades);
    }

    [Fact]
    public async Task WhenNothingIsFoundEnterAsks_ButOnlyAfterThatWasOnTheScreen()
    {
        Open();
        // Typed and entered in one breath.
        Draw(Box, new FakeUi("words", "make the xylophone taller"));
        Press(SearchKey.Enter);
        Assert.True(Box.IsOpen);
        Assert.Empty(_program.Script.Answers);
        await Program.Until(() => Look().All.Contains("Nothing in Fluint has this name."));
        await Task.Delay(400);
        Press(SearchKey.Enter);
        await Answered();
        Assert.Equal("make the xylophone taller", Assert.Single(_program.Script.Answers).Text);
    }

    [Fact]
    public async Task TheLineSaysWhatTheAgentDoes_AndUndoTakesItBack()
    {
        using var gate = new SemaphoreSlim(0);
        _program.Script.Answer = async (answer, stop) =>
        {
            await gate.WaitAsync(stop);
            await answer.Run("level-edit", System.Text.Json.JsonSerializer.SerializeToElement(new { operations = new[] { new { op = "create_box", name = "tower", min = new[] { 0, 0, 0 }, max = new[] { 1, 5, 1 } } } }));
            answer.Write("I built a **tower**. It is five high.\n\nMore about it.");
        };
        Ask("build a tower");
        Assert.Contains("The agent is thinking…", LineNow().All);
        Assert.Null(Line.Place.Fades);
        gate.Release();
        await Answered();
        var line = LineNow();
        Assert.Contains("I built a tower.", line.All);
        Assert.DoesNotContain("five high", line.All);
        Assert.Contains("1 change", line.All);
        Assert.Contains("tower", _program.Names());
        UseLine("undo");
        Assert.DoesNotContain("tower", _program.Names());
        Assert.DoesNotContain("1 change", LineNow().All);
    }

    [Fact]
    public async Task AnAnswerCanBeStopped_AndAFailureIsSaid()
    {
        _program.Script.Answer = (_, stop) => Task.Delay(Timeout.Infinite, stop);
        Ask("wait");
        UseLine("stop");
        await Answered();
        Assert.Contains("Stopped.", LineNow().All);
        Assert.NotEqual(ThemeColor.Problem, Line.Place.Mark);

        _program.Script.Answer = (_, _) => throw new InvalidOperationException("the wire is cut");
        Ask("again");
        await Answered();
        Assert.Contains("the wire is cut", LineNow().All);
        Assert.Equal(ThemeColor.Problem, Line.Place.Mark);
    }

    [Fact]
    public async Task ReplyGoesOnInTheSameChat_AndANewQuestionBeginsAnother()
    {
        Ask("first");
        await Answered();
        UseLine("reply");
        Assert.True(Box.IsOpen);
        Draw(Box, new FakeUi("reply", "second"));
        Press(SearchKey.Enter, "reply");
        await Answered();
        Assert.Equal(2, _program.Script.Answers.Count);
        Assert.Single(_program.Do(() => _program.World.Agents()));
        Ask("third");
        await Answered();
        Assert.Equal(2, _program.Do(() => _program.World.Agents()).Count);

        UseLine("open");
        Assert.Contains("chat", _layout.Opened);
        Assert.False(Line.IsOpen);
    }

    [Fact]
    public async Task WhileAQuestionIsOpenTheLineStays()
    {
        _program.Script.Answer = (answer, _) =>
        {
            answer.Write("There are two walls. Which one do you mean?");
            return Task.CompletedTask;
        };
        Ask("paint the wall");
        await Answered();
        Assert.Null(Line.Place.Fades);
        UseLine("close");
        Assert.False(Line.IsOpen);

        _program.Script.Answer = (_, stop) => Task.Delay(Timeout.Infinite, stop);
        Ask("run something");
        var approvals = _program.Packet.GetSingleton<IApprovalRequests>();
        using var asks = approvals.ShowQuestions();
        _program.Dispatcher.Invoke(() => approvals.Ask(new ApprovalQuestion { Kind = "code", Subject = "x", AskedBy = "Fake", Facts = "", Warning = "" }, () => null!));
        Assert.Contains("waits for your answer", LineNow().All);
        Assert.Null(Line.Place.Fades);
        UseLine("stop");
        await Answered();
    }

    [Fact]
    public void WithoutAnAgentOrAKeyTheTextWaitsInTheChat()
    {
        _program.Do(() => _program.World.Chosen = _program.Chats.Start("Locked"));
        Ask("build a tower");
        Assert.Contains("Locked needs a key", LineNow().All);
        Assert.Equal("build a tower", _program.World.Draft);
        Assert.Equal(["chat"], _layout.Opened);
        Assert.Empty(_program.Script.Answers);
    }

    [Fact]
    public void WithoutTheChatItSaysSo()
    {
        using var alone = new Program(services: services =>
        {
            services.AddInstance(_shelf);
            services.AddInstance(Memory.New());
            services.AddInstance(_layout.Contract);
            services.AddInstance(System.Reflection.DispatchProxy.Create<IChats, NoAgents>());
        });
        var box = alone.Packet.GetInstances<IPanelOverlay>().Single(overlay => overlay.Id == IPanelOverlays.Commander);
        var line = alone.Packet.GetInstances<IPanelOverlay>().Single(overlay => overlay.Id == "commander.line");
        var seen = alone.Dispatcher.Invoke(() =>
        {
            box.Open();
            box.Draw(new FakeUi("words", "build a tower"));
            box.Draw(new FakeUi("words", key: SearchKey.CommandEnter));
            var ui = new FakeUi();
            line.Draw(ui);
            return ui;
        });
        Assert.Contains("No AI agent is loaded", seen.All);
    }

    [Fact]
    public async Task AnAgentCanSearch_ButNotAskNorDoWhatItMayNot()
    {
        Open();
        Draw(Box, new FakeUi("words", "fl"));
        var agent = CommandCaller.Agent("Claude", "1");
        T As<T>(Func<T> action)
        {
            return _program.Dispatcher.Invoke(() =>
            {
                using (CommandContext.Enter(new CommandContext(agent, (_, _) => null!, (_, _) => null!)))
                {
                    return action();
                }
            });
        }

        FakeUi Drawn(FakeUi ui)
        {
            return As(() =>
            {
                Box.Draw(ui);
                return ui;
            });
        }

        // It has a page of its own, so the person's box stays as it is.
        Drawn(new FakeUi("words", "burn-house"));
        Assert.Equal("fl", Look().Seen.Single(control => control.Id == "words").Text);
        var seen = Drawn(new FakeUi());
        Assert.True(seen.Seen.Single(control => control.Id == "commander.commands/burn-house").IsPersonOnly);
        Assert.True(seen.Seen.Single(control => control.Id == "ask").IsPersonOnly);

        // FakeUi does not refuse, as if something were wrong with the panel.
        Drawn(new FakeUi("ask"));
        Assert.Contains("Only the person at the screen can ask an agent.", Drawn(new FakeUi()).All);
        Drawn(new FakeUi("commander.commands/burn-house"));
        Drawn(new FakeUi("run"));
        await Program.Until(() => !Drawn(new FakeUi()).All.Contains("Running"));
        Assert.Empty(_shelf.Chosen);
        Assert.Empty(_program.Script.Answers);
        Assert.Empty(_program.Do(() => _program.World.Agents()));
        Assert.True(Box.IsOpen);

        // What it may do it does as itself.
        Drawn(new FakeUi("words", "paint-room hall 1 dark"));
        Drawn(new FakeUi("commander.commands/paint-room"));
        await Program.Until(() => !_shelf.Chosen.IsEmpty);
        Assert.Equal(agent, _shelf.Chosen.Single().Choice.By);
    }

    private IPanelOverlay Box => _program.Packet.GetInstances<IPanelOverlay>().Single(overlay => overlay.Id == IPanelOverlays.Commander);

    private IPanelOverlay Line => _program.Packet.GetInstances<IPanelOverlay>().Single(overlay => overlay.Id == "commander.line");

    private void Open()
    {
        _program.Dispatcher.Invoke(Box.Open);
    }

    private void Type(string words)
    {
        Open();
        Assert.True(Draw(Box, new FakeUi("words", words)).IsUsed);
        Settled();
    }

    // The searches run beside the frames.
    private FakeUi Settled()
    {
        var finder = _program.Packet.GetSingleton<IFinder>();
        var words = Look().Seen.Single(control => control.Id == "words").Text;
        Program.Until(() => _program.Dispatcher.Invoke(() => finder.Find(words.Trim()).IsDone)).Wait();
        return Look();
    }

    private void Press(SearchKey key, string field = "words")
    {
        Assert.True(Draw(Box, new FakeUi(field, key: key)).IsUsed, $"There is no {field}.");
    }

    private void Use(string control, string? value = null)
    {
        Assert.True(Draw(Box, new FakeUi(control, value)).IsUsed, $"There is no {control} to use.");
    }

    private void UseLine(string control)
    {
        Assert.True(Draw(Line, new FakeUi(control)).IsUsed, $"There is no {control} to use.");
    }

    private void Ask(string text)
    {
        Open();
        Draw(Box, new FakeUi("words", text));
        Press(SearchKey.CommandEnter);
        Assert.False(Box.IsOpen, Look().All);
    }

    private FakeUi Look()
    {
        return Draw(Box, new FakeUi());
    }

    private FakeUi LineNow()
    {
        return Draw(Line, new FakeUi());
    }

    private List<(string? Id, string Text, bool IsEnabled, bool IsPersonOnly)> Rows()
    {
        return [.. Look().Seen.Where(control => control.Id != null && control.Id != "words")];
    }

    private FakeUi Draw(IPanelOverlay overlay, FakeUi ui)
    {
        return _program.Dispatcher.Invoke(() =>
        {
            overlay.Draw(ui);
            return ui;
        });
    }

    private Task Told(string text)
    {
        return Program.Until(() => LineNow().All.Contains(text));
    }

    private Task Answered()
    {
        return Program.Until(() => _program.Do(() => _program.World.Agents().All(chat => _program.World.AnswerOf(chat).IsNone)));
    }

    /// <summary>Only remembers what was opened.</summary>
    private sealed class Layout
    {
        public Layout()
        {
            Contract = System.Reflection.DispatchProxy.Create<IPanelLayout, Proxy>();
            ((Proxy)(object)Contract).Opened = Opened;
        }

        public IPanelLayout Contract { get; }

        public List<string> Opened { get; } = [];

        public class Proxy : System.Reflection.DispatchProxy
        {
            public List<string> Opened { get; set; } = [];

            protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
            {
                if (method!.Name == "Open")
                {
                    Opened.Add((string)args![0]!);
                }

                return null;
            }
        }
    }

    public class NoAgents : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
        {
            return method!.Name == "get_Agents" ? Array.Empty<string>() : null;
        }
    }
}

/// <summary>An agent that cannot answer without a key.</summary>
public sealed class LockedAgent : IChatAgent
{
    public string Name => "Locked";

    public ChatKey? Key => new("locked.api-key", "API key", "Ask for one.");

    public Task Answer(IAnswer answer, CancellationToken stop)
    {
        throw new InvalidOperationException("Nobody may ask this one.");
    }
}
