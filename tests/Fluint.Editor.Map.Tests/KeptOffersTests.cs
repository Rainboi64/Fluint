//
// KeptOffersTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Start;
using Fluint.Layer.Commands;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Fluint.Layer.UI.Panels;
using Fluint.Storage;
using ImGuiNET;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What a person sees of unsaved work after a crash: rows on the start screen, or a small notice. What is kept and when is in Fluint.Levels.Tests.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class KeptOffersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fluint-offers-").FullName;
    private KeptFiles _files = null!;
    private WindowLab _lab = null!;

    public KeptOffersTests()
    {
        Open();
    }

    private KeptOffers Offers => _lab.Window.Start.Kept;

    private KeptPanel Notice => _lab.Packet.GetInstances().OfType<KeptPanel>().Single();

    private LevelDocument Level => _lab.Workspace.Current!;

    public void Dispose()
    {
        _files.Dispose();
        _lab.Dispose();
        Directory.Delete(_root, true);
    }

    [Fact]
    public void WithoutACrashThereIsNothing()
    {
        Assert.False(Notice.IsOpen);
        Show();
        Assert.DoesNotContain(_lab.Panels.Read(StartPanel.PanelId).Controls, control => control.Id?.StartsWith("kept.", StringComparison.Ordinal) == true);
        Assert.Equal(StartScreen.New, _lab.Window.Start.Chosen);
    }

    [Fact]
    public void OnTheStartScreenItIsFirstAndEnterOpensIt()
    {
        CrashWith("colosseum");
        Show();
        var offer = Assert.Single(Offers.Shown);
        Assert.Equal("colosseum", Offers.TitleOf(offer));
        Assert.Matches(@"^\d\d:\d\d$|^yesterday", Offers.TimeOf(offer));
        Assert.Equal(KeptOffers.IdOf(offer), _lab.Window.Start.Chosen);
        _lab.Press(Key.Enter, ImGuiKey.Enter);
        Assert.False(_lab.Window.Start.IsOpen);
        Assert.Equal(("levels/colosseum.level", true, 2), (Level.Path, Level.IsModified, Level.Objects().Count));
        Assert.False(Notice.IsOpen);
        Assert.Empty(Offers.Shown);
        Assert.True(_lab.Window.Files.Save());
        Assert.False(Level.IsModified);
    }

    [Fact]
    public void WhoWentPastTheStartScreenGetsANotice_ThatWaits()
    {
        CrashWith("colosseum");
        Assert.True(Notice.IsOpen);
        _lab.Frame(600); // Ten seconds.
        Assert.True(Notice.IsOpen);
        // It takes no key and no dialog is open: work goes on.
        Assert.False(_lab.Window.IsAsking);
        Build();
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.True(Notice.IsOpen);
        Press(KeptPanel.PanelId, "later");
        Assert.False(Notice.IsOpen);

        // It is still there, now and the next time.
        Show();
        Assert.Single(Offers.Shown);
        Restart();
        Assert.True(Notice.IsOpen);
    }

    [Fact]
    public void WhoeverHasSeenItOnTheStartScreenGetsNoNoticeToo()
    {
        CrashWith("colosseum");
        Show();
        _lab.Press(Key.Escape, ImGuiKey.Escape);
        Assert.False(_lab.Window.Start.IsOpen);
        Assert.False(Notice.IsOpen);
        Assert.Single(Offers.Shown);
    }

    [Fact]
    public void WhatIsNotSavedNowIsAskedAboutFirst()
    {
        CrashWith("colosseum");
        Build();
        var mine = Level;
        Press(KeptPanel.PanelId, "open");
        Assert.Same(mine, _lab.Window.Files.Question);
        _lab.Window.Files.Cancel();
        Assert.Single(Offers.Shown);

        // A program is told.
        Assert.Contains("not saved", _lab.Ask("kept-open", new { }).Message);
        Assert.Same(mine, Level);

        Press(KeptPanel.PanelId, "open");
        _lab.Window.Files.GoOn();
        Assert.Equal("levels/colosseum.level", Level.Path);
        Assert.DoesNotContain(mine, _lab.Workspace.Documents);
    }

    [Fact]
    public void ThrownAwayCanBeTakenBackInTheMessageAndOnTheStartScreen()
    {
        CrashWith("colosseum");
        Offers.ThrowAway(Offers.Notice!); // Only a person can press it.
        _lab.Frame(2);
        Assert.False(Notice.IsOpen);
        Assert.True(_lab.Window.CanTakeBack);
        _lab.Window.TakeBack();
        _lab.Frame(2);
        var offer = Assert.Single(Offers.Shown);

        Offers.ThrowAway(offer);
        Show();
        Assert.Empty(Offers.Shown);
        Press(StartPanel.PanelId, $"{KeptOffers.IdOf(offer)}.back");
        Assert.Single(Offers.Shown);
        Offers.ThrowAway(offer);
        Restart();
        Assert.False(Notice.IsOpen);
        Assert.Empty(Offers.ThrownAway);
    }

    [Fact]
    public void AnAgentCanOpenItAndNotThrowItAway()
    {
        CrashWith("colosseum");
        Assert.True(_lab.Panels.Read(KeptPanel.PanelId).Controls.Single(control => control.Id == "throw").IsPersonOnly);
        Show();
        Assert.True(_lab.Panels.Read(StartPanel.PanelId).Controls.Single(control => control.Id?.EndsWith(".throw", StringComparison.Ordinal) == true).IsPersonOnly);
        Assert.Contains("colosseum", _lab.Ask("start", new { }).Message);
        Assert.Equal(CommandStatus.Success, _lab.Ask("kept-open", new { }).Status);
        _lab.Frame(2);
        Assert.False(_lab.Window.Start.IsOpen);
        Assert.Equal("levels/colosseum.level", Level.Path);
    }

    [Fact]
    public void SeveralCrashesAreSeveralRows()
    {
        foreach (var name in new[] { "one", "two", "three", "four" })
        {
            CrashWith(name);
            Offers.PutOff();
        }

        Show();
        Assert.Equal(["four", "three", "two"], Offers.Shown.Select(Offers.TitleOf));
        Assert.Equal(1, Offers.More);
    }

    [Fact]
    public void WhatDoesNotWorkIsSaidOnce()
    {
        CrashWith("colosseum");
        File.WriteAllText(Directory.GetFiles(_files.Folder, "*.kept", SearchOption.AllDirectories).Single(), "damaged");
        Restart();
        Assert.Contains("cannot be read", _lab.Map.Message.Text);
        _lab.Map.Dismiss();
        _lab.Frame(5);
        Assert.True(double.IsPositiveInfinity(_lab.Map.Message.Age));
        Assert.False(Notice.IsOpen);
    }

    // Saves a level, builds one more block, waits until that is kept, and ends without a word.
    private void CrashWith(string name)
    {
        var level = _lab.Documents.Create();
        _lab.Workspace.Documents.Clear();
        _lab.Workspace.Documents.Add(level);
        _lab.Workspace.Current = level;
        Build();
        _lab.Documents.Save(level, $"levels/{name}.level");
        Build();
        var kept = _lab.Packet.GetSingleton<IKeptWork>();
        Patient.Until(() => kept.KeptAt(level) != null, kept.Update);
        Restart();
    }

    private void Build()
    {
        Assert.Equal(CommandStatus.Success, _lab.Ask("level-edit", new { operations = new[] { new { op = "create_box", min = new[] { 0, 0, 0 }, max = new[] { 1, 1, 1 } } } }).Status);
    }

    private void Show()
    {
        _lab.Workspace.Start.Show(Level);
        _lab.Frame(3);
        Assert.True(_lab.Window.Start.IsOpen);
    }

    private void Press(string panel, string control)
    {
        _lab.Panels.Press(panel, control);
        _lab.Frame(2);
    }

    private void Restart()
    {
        _files.Dispose(); // The system lets go of them.
        _lab.Dispose();
        Open();
    }

    private void Open()
    {
        _files = new KeptFiles(Path.Combine(_root, "kept"));
        _lab = new WindowLab(folder: Path.Combine(_root, "project"), kept: _files);
        _lab.Workspace.Start.Close();
    }
}
