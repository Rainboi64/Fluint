//
// CommanderTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Text.Json;
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.Finding;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using Xunit.Abstractions;
using V3 = Fluint.Layer.Mathematics.Vector3;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Tests;

/// <summary>The Commander in the whole window: who has the keyboard, and what choosing does to the editor.</summary>
[Collection("ImGui")]
public sealed class CommanderTests : IDisposable
{
    private readonly WindowLab _lab;
    private readonly ITestOutputHelper _output;
    private readonly ApprovalPromptTests.Questions _questions = new();

    public CommanderTests(ITestOutputHelper output)
    {
        (_output, _lab) = (output, new WindowLab(_questions, commander: true));
    }

    private MapController Map => _lab.Map;

    private IPanelOverlay Commander => _lab.Packet.GetInstances<IEditorPanel>().OfType<IPanelOverlay>().Single(overlay => overlay.Id == IPanelOverlays.Commander);

    private IPanelOverlay Line => _lab.Packet.GetInstances<IEditorPanel>().OfType<IPanelOverlay>().Single(overlay => overlay.Id == "commander.line");

    private IFinder Finder => _lab.Packet.GetSingleton<IFinder>();

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void AnObjectIsFoundSelectedAndShown_AndNoLetterReachesTheEditor()
    {
        Box("crate", new V3(30, 0, 30), new V3(31, 1, 31));
        Box("tower", new V3(0, 0, 0), new V3(1, 5, 1));
        Select("tower");
        OpenBox();
        Assert.True(ImGui.GetIO().WantTextInput);

        // B is the block tool and Delete would delete the tower.
        Type("crb");
        Tap(Key.B, ImGuiKey.B);
        Tap(Key.Backspace, ImGuiKey.Backspace);
        Tap(Key.Delete, ImGuiKey.Delete);
        Assert.Equal(("select", 1), (Map.State.Tool, Map.Document.FindByName("tower").Count));
        Type("ate");
        ChooseFirst("crate", "crate");
        Assert.Equal(["crate"], Selected());
        Assert.True(Vector2.Distance(_lab.On(LevelView.Top, new V3(30.5f, 1, 30.5f)), Middle(LevelView.Top)) < 60);

        // The keyboard belongs to the editor again.
        _lab.Frame(5);
        Assert.False(ImGui.GetIO().WantTextInput);
        Tap(Key.B, ImGuiKey.B);
        Assert.Equal("block", Map.State.Tool);
    }

    [Theory]
    [InlineData("a tool")]
    [InlineData("edit mode")]
    [InlineData("a tool that waits")]
    public void WhateverWasInTheHand_AnObjectThatIsChosenIsSelected(string hand)
    {
        Box("crate", new V3(30, 0, 30), new V3(31, 1, 31));
        Box("tower", new V3(0, 0, 0), new V3(1, 5, 1));
        Select("tower");
        if (hand == "edit mode")
        {
            Map.Edit.Enter();
        }
        else
        {
            Map.State.Tool = hand == "a tool" ? "block" : "repeat";
        }

        _lab.Frame(3);
        OpenBox();
        Type("crate");
        ChooseFirst("crate", "crate");
        _lab.Frame(3);
        Assert.Equal(["crate"], Selected());
        Assert.Equal(("select", false), (Map.State.Tool, Map.Edit.IsOn));
        Assert.Equal(2, Map.Document.Objects().Count);
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("qqqq")]
    [InlineData("tower")]
    public void NoSourceFails_WhateverIsTyped(string words)
    {
        Box("tower", new V3(0, 0, 0), new V3(1, 5, 1));
        Assert.Empty(Finder.FindNow(words).Problems);
    }

    [Fact]
    public void WithSeveralThatFit_AllCanBeSelected_AndOneMoreCanBeAdded()
    {
        for (var i = 1; i <= 7; i++)
        {
            Box($"wall-{i}", new V3(i * 3, 0, 0), new V3(i * 3 + 1, 1, 1));
        }

        Box("tower", new V3(0, 0, 9), new V3(1, 5, 10));
        OpenBox();
        Type("wall");
        Patient.Until(() => Finder.Find("wall").IsDone, () => _lab.Frame());
        _lab.Frame(2);
        ImGui.GetIO().AddKeyEvent(ImGuiKey.ModShift, true);
        Enter();
        ImGui.GetIO().AddKeyEvent(ImGuiKey.ModShift, false);
        Assert.Equal(7, Selected().Length);
        Assert.DoesNotContain("tower", Selected());

        // By an agent it is the same row, without the keyboard.
        Ask("panel-set", new { panel = "commander", control = "words", value = "wall" });
        var all = ForAgent().Single(control => control.Label == "Select all 7");
        Assert.Equal(["Shift+Enter"], all.Look!.Keys);
        Map.Session.Selection = LevelSelection.Empty;
        Assert.Equal(CommandStatus.Success, Ask("panel-press", new { panel = "commander", control = all.Id }).Status);
        Assert.Equal(7, Selected().Length);

        // It is not what somebody used last: next time these words mean something else.
        OpenBox();
        _lab.Frame(3);
        Assert.DoesNotContain(_lab.Panels.Read(IPanelOverlays.Commander).Controls, control => control.Label.StartsWith("Select all", StringComparison.Ordinal));

        Ask("panel-set", new { panel = "commander", control = "words", value = "tower" });
        var tower = ForAgent().First(control => control.Label == "tower");
        Ask("panel-press", new { panel = "commander", control = tower.Id, action = "add" });
        Assert.Equal(8, Selected().Length);
        Ask("panel-press", new { panel = "commander", control = tower.Id, action = "add" });
        Assert.Equal(7, Selected().Length);
        Assert.Contains(ForAgent(), control => control.Label == "7 selected");
    }

    [Fact]
    public void WhatIsInAGroupOrInAPrefabIsFoundToo_AndAnObjectComesFirst()
    {
        Box("handle", new V3(0, 0, 0), new V3(1, 1, 1));
        Box("leaf", new V3(2, 0, 0), new V3(3, 1, 1));
        Box("undoing", new V3(9, 0, 0), new V3(10, 1, 1));
        Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects.Where(item => item.Name != "undoing").Select(item => item.Id));
        Map.Actions.Group();
        _lab.Frame(2);
        Choose("leaf", "map.objects/");
        Assert.Equal(["leaf"], Selected());

        // The group becomes a prefab. What is inside belongs to its file, so the copy is what can be selected.
        Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects.Single(item => item.Kind == LevelObjectKind.Group).Id);
        Assert.Null(Map.Actions.MakePrefab("door"));
        _lab.Frame(2);
        var copy = Selected();
        Map.Session.Selection = LevelSelection.Empty;
        var found = Finder.FindAll("leaf").Groups[0].Items[0].Item;
        Assert.Equal(("leaf", $"in {copy[0]}"), (found.Title, found.Note));
        Choose("leaf", "map.objects/");
        Assert.Equal(copy, Selected());

        Assert.Equal("undoing", Finder.FindAll("undo").Groups[0].Items[0].Item.Title);
    }

    [Fact]
    public void EveryRowShowsItsKeys_AndIsFoundByOtherWords()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Select("crate");
        Assert.Equal(["R"], Of("rotate", "Turn").Keys);
        Assert.Equal(["Q", "D", "M"], Of("flip", "Mirror").Keys);
        Assert.Equal(["B"], Of("block", "Block").Keys);
        Assert.Equal([$"{CommandKey.Name}+1"], Of("objects", "Objects").Keys);
        // A name that has the word comes before something that is only sometimes called like that.
        var all = Finder.FindAll("copy").Groups.SelectMany(group => group.Items).Select(item => item.Item.Title).ToList();
        Assert.True(all.IndexOf("Copy") < all.IndexOf("Duplicate"), string.Join(", ", all));

        Choose("mirror", "map.menu/wheel.copy.mirror");
        Assert.Equal("repeat", Map.State.Tool);

        Found Of(string words, string title)
        {
            return Finder.FindAll(words).Groups.SelectMany(group => group.Items).First(item => item.Item.Title == title).Item;
        }
    }

    [Fact]
    public void EscTheKeyAndAClickOutsideCloseIt()
    {
        OpenBox();
        Tap(Key.Escape, ImGuiKey.Escape);
        Assert.False(Commander.IsOpen);
        OpenBox();
        Shortcut();
        Assert.False(Commander.IsOpen);
        OpenBox();
        Box("crate", new V3(0, 0, 0), new V3(4, 4, 4));
        _lab.Click(_lab.On(LevelView.Front, new V3(2, 2, 4)));
        Assert.False(Commander.IsOpen);
        Assert.Empty(Selected()); // The click only closed it.
        OpenBox();
    }

    [Fact]
    public void FromATextField_TheKeyboardGoesBackToIt()
    {
        _lab.Click(new Vector2(120, 50));
        Assert.True(ImGui.GetIO().WantTextInput);
        Type("ab");
        OpenBox();
        Type("xyz");
        Tap(Key.Escape, ImGuiKey.Escape);
        _lab.Frame(4);
        Assert.True(ImGui.GetIO().WantTextInput);
        Type("c");
        Assert.Contains(_lab.Panels.Read("map.objects").Controls, control => control.Value as string == "abc");
    }

    [Fact]
    public void WhatATool_IsInTheMiddleOf_GoesOnAfterIt()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Select("crate");
        _lab.Move(_lab.On(LevelView.Top, new V3(0.5f, 1, 0.5f)));
        Tap(Key.G, ImGuiKey.G);
        Assert.True(Map.Transform.IsRunning);
        OpenBox();
        Type("block");
        ChooseFirst("block", "Block");

        // Refused in words, and still in the middle of it.
        Assert.True(Map.Transform.IsRunning);
        Assert.Contains("Finish what you are drawing", string.Join(" ", Texts("commander.line")));
        OpenBox();
        Tap(Key.Escape, ImGuiKey.Escape);
        Assert.True(Map.Transform.IsRunning);
        Tap(Key.Escape, ImGuiKey.Escape);
        Assert.False(Map.Transform.IsRunning);

        // With the button down, while a block is drawn, the key does nothing.
        Map.State.Tool = "block";
        _lab.Move(_lab.On(LevelView.Top, new V3(3, 0, 3)));
        _lab.Down();
        _lab.Move(_lab.On(LevelView.Top, new V3(5, 0, 5)));
        Shortcut();
        Assert.False(Commander.IsOpen);
        _lab.Up();
        Assert.Equal(2, Map.Scene.Objects.Count);

        // The new block can still be adjusted after a look into the box.
        OpenBox();
        Tap(Key.Escape, ImGuiKey.Escape);
        Assert.Equal("block", Map.State.Tool);
    }

    [Fact]
    public void ToolsMenusPanelsAndFilesDoWhatTheySay()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Choose("block", "map.tools/block");
        Assert.Equal("block", Map.State.Tool);

        Choose("undo", "map.menu/");
        Assert.Empty(Map.Document.FindByName("crate"));

        _lab.Layout.Close("map.files", "You");
        _lab.Frame(3);
        Assert.False(_lab.Layout.IsOpen("map.files"));
        Choose("files", "commander.panels/map.files");
        Assert.True(_lab.Layout.IsOpen("map.files"));

        _lab.Project.Write("art/house.drawing", [1]);
        Choose("house", "map.files/art/house.drawing");
        Assert.Equal("You opened art/house.drawing", System.Text.Encoding.UTF8.GetString(_lab.Project.Read("opened.txt")));
        _lab.Project.Write("art/broken.drawing", [1]);
        Choose("broken", "map.files/art/broken.drawing");
        _lab.Frame(2);
        Assert.True(Map.Message.IsProblem || Line.IsOpen);
    }

    [Fact]
    public void WhatACommandChanges_IsAStepInTheUndoListOfThePerson()
    {
        var steps = Map.Session.History.Undo.Count;
        var found = Finder.FindAll("level-edit").Groups.SelectMany(group => group.Items).First(item => item.Item.Id == "level-edit");
        var values = new Dictionary<string, string> { ["operations"] = """[{"op":"create_box","name":"post","min":[0,0,0],"max":[1,1,1]}]""" };
        var outcome = Finder.Choose(found, new FoundChoice(CommandCaller.Person("Ann"), values)).Result;
        Assert.False(outcome.IsProblem, outcome.Text);
        Assert.Single(Map.Document.FindByName("post"));
        Assert.Equal(steps + 1, Map.Session.History.Undo.Count);
    }

    [Fact]
    public void TheLineFadesByItself_ButNotUnderTheMouse()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1)); // An empty level has a line of its own.
        OpenBox();
        Type("level-grid --size 0.5");
        ChooseFirst("level-grid --size 0.5", "level-grid");
        _lab.Frame(5);
        Assert.True(Line.IsOpen);
        Assert.Contains("0.5 m", string.Join(" ", Texts("commander.line")));
        Assert.Equal(0.5f, Map.Session.Grid.Size);

        // At the bottom of the views in the middle.
        var views = Map.State.Panes.Values;
        _lab.Move(new Vector2((views.Min(pane => pane.Position.X) + views.Max(pane => pane.Position.X + pane.Size.X)) / 2, views.Max(pane => pane.Position.Y + pane.Size.Y) - 32));
        _lab.Frame(60 * 12);
        Assert.True(Line.IsOpen);
        _lab.Move(new Vector2(800, 300));
        _lab.Frame(60 * 4);
        Assert.True(Line.IsOpen);

        // While a question waits for the person it stays, and has its whole time again after that.
        var question = _questions.Ask(new ApprovalQuestion { Kind = "code", Subject = "x", AskedBy = "claude", Facts = "", Warning = "" }, () => null!);
        _lab.Frame(60 * 12);
        Assert.True(Line.IsOpen);
        _questions.Refuse(question.Id);
        _lab.Frame(60 * 4);
        Assert.True(Line.IsOpen);
        _lab.Frame(60 * 5);
        Assert.False(Line.IsOpen);
    }

    [Fact]
    public void AnAgentReadsAndUsesItThroughThePanelCommands_ButCannotAsk()
    {
        Box("crate", new V3(0, 0, 0), new V3(1, 1, 1));
        Assert.True(Ask("panel-set", new { panel = "commander", control = "words", value = "crate" }).Status == CommandStatus.Success);
        var read = JsonSerializer.Serialize(Ask("panel-read", new { panel = "commander" }).Data);
        Assert.Contains("map.objects/", read);
        var refused = Ask("panel-press", new { panel = "commander", control = "ask" });
        Assert.Equal(CommandStatus.Failure, refused.Status);
        Assert.Contains("Only the person at the screen", refused.Message);
        Assert.False(Commander.IsOpen);

        // The menus are the person's.
        Ask("panel-set", new { panel = "commander", control = "words", value = "undo" });
        var undo = ForAgent();
        Assert.All(undo.Where(control => control.Id?.StartsWith("map.menu/", StringComparison.Ordinal) == true), control => Assert.True(control.IsPersonOnly));
    }

    [Fact]
    public void TheEmptyBoxBeginsWithTheUsualPanels()
    {
        OpenBox();
        _lab.Frame(5);
        var controls = _lab.Panels.Read(IPanelOverlays.Commander).Controls.Where(control => control.Kind == PanelControlKind.Row).Select(control => control.Id);
        Assert.Equal(["commander.panels/map.objects", "commander.panels/map.details", "commander.panels/map.files", "commander.panels/script"], controls);
    }

    [Fact]
    public void WithFiftyThousandObjectsAndThousandsOfFiles_EachLetterIsQuick()
    {
        const int count = 50_000;
        for (var i = 0; i < 5000; i++)
        {
            File.WriteAllBytes(Directory.CreateDirectory(Path.Combine(_lab.Workspace.ProjectFolder, $"folder{i % 50}")).FullName + $"/picture{i}.png", []);
        }

        MapDriver.Fill(Map.Editor, Map.Session, count, i => ($"{(i % 2 == 0 ? "brick" : "stone")}-{i}", new V3(i % 250 * 2, 0, i / 250 * 2)));
        _lab.Frame(5);
        var plain = new List<double>();
        for (var i = 0; i < 60; i++)
        {
            plain.Add(Time(() => _lab.Frame()));
        }

        Finder.FindAll("a");
        var work = 0L;
        var (first, whole, thread) = (0.0, new List<double>(), new List<double>());
        foreach (var words in new[] { "b", "br", "bri", "brick", "brick-4", "brick-47", "brick-471", "wall", "sotne 77", "picture 499", "pic", "p" })
        {
            var start = Stopwatch.GetTimestamp();
            thread.Add(Time(() => work = Math.Max(work, Measured.Bytes(() => Finder.Find(words)))));
            Patient.Until(() => Finder.Find(words).IsDone);

            whole.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            first = first == 0 ? whole[0] : first;
        }

        // A new frame of the window while the box is open and searching.
        Shortcut();
        var open = new List<double>();
        foreach (var letter in "brick-47110")
        {
            ImGui.GetIO().AddInputCharacter(letter);
            for (var i = 0; i < 6; i++)
            {
                open.Add(Time(() => _lab.Frame()));
            }
        }

        foreach (var list in new[] { plain, whole, thread, open })
        {
            list.Sort();
        }

        _output.WriteLine($"{count} objects, 5000 files. First letter {first:0.0} ms. All results after {whole[whole.Count / 2]:0.0} ms (worst {whole[^1]:0.0}). "
                         + $"Of the main thread {thread[thread.Count / 2]:0.00} ms (worst {thread[^1]:0.00}). Frame without the box {plain[30]:0.0} ms, with it {open[open.Count / 2]:0.0} ms (worst {open[^1]:0.0}).");
        Assert.InRange(work, 0, 500_000); // Of the frame. The names are looked through on another thread.
        Measured.Under(1000, whole[^1], "all results");
        Measured.Under(50, thread[^1], "of the main thread");
    }

    private static double Time(Action action)
    {
        var start = Stopwatch.GetTimestamp();
        action();
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // An agent has a page of its own in the box, which is not the one on the screen.
    private IReadOnlyList<PanelControl> ForAgent()
    {
        using (_lab.As(CommandCaller.Agent("claude", "1")))
        {
            return _lab.Panels.Read(IPanelOverlays.Commander).Controls;
        }
    }

    private CommandResult Ask(string command, object arguments)
    {
        return _lab.Ask(command, arguments);
    }

    private void Box(string name, V3 min, V3 max)
    {
        var result = Map.Editor.ExecuteJson(Map.Session, LevelJson.Serialize(new { op = "create_box", name, min, max }));
        Assert.True(result.Ok, result.Error?.Message);
        _lab.Frame(2);
    }

    private void Select(string name)
    {
        Map.Session.Selection = LevelSelection.Of(Map.Scene.Objects.Single(item => item.Name == name).Id);
        _lab.Frame(6);
    }

    private string[] Selected()
    {
        return [.. Map.Session.SelectedObjects().Select(Map.Document.NameOf)];
    }

    private Vector2 Middle(LevelView view)
    {
        var pane = Map.State.Panes[view.Id()];
        return new Vector2(pane.Position.X + pane.Size.X / 2, pane.Position.Y + pane.Size.Y / 2);
    }

    private string[] Texts(string panel)
    {
        return [.. _lab.Panels.Read(panel).Controls.Select(control => control.Label)];
    }

    private void Tap(Key key, ImGuiKey same)
    {
        _lab.Press(key, same);
    }

    private void Type(string text)
    {
        ImGui.GetIO().AddInputCharactersUTF8(text);
        _lab.Frame(3);
    }

    private void Shortcut()
    {
        _lab.Input.Press(Key.LeftControl);
        _lab.Press(Key.K, ImGuiKey.K);
        _lab.Input.Release(Key.LeftControl);
        _lab.Frame(3);
    }

    private void OpenBox()
    {
        Shortcut();
        Assert.True(Commander.IsOpen);
    }

    // Enter waits until everything has been searched, because something better can still come. The searches run beside the frames.
    private void ChooseFirst(string words, string title)
    {
        Patient.Until(() => Finder.Find(words) is { IsDone: true } results && results.Groups.SelectMany(group => group.Items).Any(item => item.Item.Title == title),
            () => _lab.Frame(), what: $"{title} is found");
        _lab.Frame(2);
        Enter();
    }

    private void Enter()
    {
        Tap(Key.Enter, ImGuiKey.Enter);
        Patient.Until(() => !Commander.IsOpen, () => _lab.Frame());
    }

    private void Choose(string words, string start)
    {
        var found = Finder.FindAll(words).Groups.SelectMany(group => group.Items).First(item => $"{item.Source}/{item.Item.Id}".StartsWith(start, StringComparison.Ordinal));
        OpenBox();
        Type(words);
        Patient.Until(() => Finder.Find(words).IsDone, () => _lab.Frame());
        _lab.Frame(2);

        // With the keys, wherever it is in the list.
        var rows = Finder.FindAll(words).Groups.SelectMany(group => group.Items).ToList();
        for (var i = rows.FindIndex(item => (item.Source, item.Item.Id) == (found.Source, found.Item.Id)); i > 0; i--)
        {
            Tap(Key.Down, ImGuiKey.DownArrow);
        }

        Enter();
        _lab.Frame(4);
    }
}

internal static class Finding
{
    /// <summary>Like <see cref="IFinder.FindNow" />, which gives up after a second.</summary>
    public static FindResults FindAll(this IFinder finder, string words)
    {
        FindResults? results = null;
        Patient.Until(() => (results = finder.FindNow(words)).IsDone, what: $"\"{words}\" is found");
        return results!;
    }
}
