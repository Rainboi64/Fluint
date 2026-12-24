//
// PanelMessageTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Numerics;
using Fluint.Layer.Commands;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Assert = Xunit.Assert;

namespace Fluint.Implementation.Threading.Tests;

/// <summary>The controls that the chat brought: a field for messages, one for keys, a part that scrolls, and cards.</summary>
[Collection("ImGui")]
public sealed class PanelMessageTests
{
    private static readonly Vector2 InField = PanelLab.Origin + new Vector2(40, 8);

    [Fact]
    public void EnterSendsAMessage_AndTheNextOneCanBeTypedAtOnce()
    {
        var (text, sent) = ("", new List<string>());
        using var lab = new PanelLab(ui =>
        {
            if (ui.Compose("message", ref text, "Write"))
            {
                sent.Add(text);
                text = "";
            }

            ui.Canvas("elsewhere", 100, _ => { });
        });
        lab.Type(InField, "Hello");
        Assert.Equal(["Hello"], sent);
        lab.Frame("test.first");
        lab.Frame("test.first");
        ImGui.GetIO().AddInputCharactersUTF8("Again");
        lab.Frame("test.first");
        lab.Frame("test.first");
        Assert.Equal("Again", text);

        // Going somewhere else keeps what is written and sends nothing.
        lab.Click(PanelLab.Origin + new Vector2(60, 80));
        Assert.Equal("Again", text);
        Assert.Single(sent);

        Assert.Equal(CommandStatus.Success, lab.Ask("panel-set", new { panel = "test.first", control = "message", value = "From an agent" }).Status);
        Assert.Equal(["Hello", "From an agent"], sent);
    }

    [Fact]
    public void ASecretComesOnce_AndNoAgentSeesOrSetsIt()
    {
        var values = new List<string>();
        using var lab = new PanelLab(ui =>
        {
            if (ui.Secret("key", out var value, ""))
            {
                values.Add(value);
            }
        });
        lab.Click(InField);
        ImGui.GetIO().AddInputCharactersUTF8("very-secret");
        lab.Frame("test.first");
        lab.Frame("test.first");
        Assert.DoesNotContain("very-secret", PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
        Assert.Empty(values);

        lab.Type(InField, "very-secret");
        Assert.Equal(["very-secret"], values);
        lab.Frame("test.first");
        lab.Frame("test.first");
        Assert.Single(values);

        var answer = lab.Ask("panel-set", new { panel = "test.first", control = "key", value = "mine" });
        Assert.Equal(CommandStatus.Failure, answer.Status);
        Assert.Contains("Only the person", answer.Message);
        Assert.Single(values);
    }

    [Fact]
    public void WhatIsBelowStaysInSight_AndTheEndIsFollowedUntilThePersonScrollsAway()
    {
        var (lines, end, below, first, last) = (100, "a", 0f, 0f, 0f);
        using var lab = new PanelLab(ui => ui.Scroll("messages", () =>
        {
            for (var i = 0; i < lines; i++)
            {
                ui.Text($"Line {i}");
                first = i == 0 ? ImGui.GetItemRectMin().Y : first;
                last = ImGui.GetItemRectMax().Y;
            }
        }, () =>
        {
            ui.Button("stop", "Stop");
            below = ImGui.GetItemRectMax().Y;
        }, end));

        // Not for an agent: a panel that is read has no window to measure.
        Frames();
        Assert.InRange(below, 560, 600);
        Assert.InRange(last, below - 60, below);

        lines = 120;
        Frames();
        Assert.InRange(last, below - 60, below);

        var io = ImGui.GetIO();
        io.AddMousePosEvent(50, 300);
        Frames();
        io.AddMouseWheelEvent(0, 100);
        Frames();
        lines = 140;
        Frames();
        Assert.True(first > 0, $"It is not at the top any more: {first}.");

        end = "b";
        Frames();
        Assert.InRange(last, below - 60, below);

        void Frames()
        {
            for (var i = 0; i < 20; i++)
            {
                lab.Frame("test.first");
            }
        }
    }

    [Fact]
    public void ACardKeepsItsControlsInside_AndAFailureInItDoesNotMoveTheRest()
    {
        var (inside, after, fails) = ((0f, 0f), 0f, false);
        using var lab = new PanelLab(ui =>
        {
            using (ui.Card())
            {
                ui.Button("a", "A");
                inside = (ImGui.GetItemRectMin().X, ImGui.GetItemRectMax().X);
                if (fails)
                {
                    throw new InvalidOperationException("no");
                }
            }
        }, ui =>
        {
            ui.Button("b", "B");
            after = ImGui.GetItemRectMin().X;
        });
        lab.Frame("test.first", "test.second");
        Assert.Equal(PanelLab.Origin.X, after);
        Assert.InRange(inside.Item1, after + 1, after + 20);
        Assert.InRange(inside.Item2, 270, 300 - PanelLab.Origin.X - 1);
        fails = true;
        lab.Frame("test.first", "test.second");
        Assert.Equal(PanelLab.Origin.X, after);
        Assert.True(lab.Frame("test.first", "test.second") > 0);
    }

    [Fact]
    public void AnAgentSeesWhatIsInScrollsAndCards()
    {
        using var lab = new PanelLab(ui => ui.Scroll("messages", () =>
        {
            using (ui.Card())
            {
                ui.Text("Wall", ThemeColor.Muted);
            }
        }, () => ui.Button("stop", "Stop")));
        Assert.Equal(["Wall", "Stop"], lab.Host.Read("test.first").Controls.Select(control => control.Label));
    }
}
