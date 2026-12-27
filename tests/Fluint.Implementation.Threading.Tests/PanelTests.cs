#nullable enable

using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Fluint.Layer.Approvals;
using Fluint.Layer.Commands;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.SDK.Base;
using Fluint.UI.Base.Panels;
using ImGuiNET;

namespace Fluint.Implementation.Threading.Tests;

[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class PanelTests
{
    // Inside the first control of a panel that has no label: near its left edge.
    private static readonly Vector2 First = PanelLab.Origin + new Vector2(30, 8);

    // ---- what an agent sees and does ----

    [Fact]
    public void AnAgent_ReadsAPanelThatWasNeverOnTheScreen()
    {
        using var lab = new PanelLab();

        Assert.Equal(
            """{"panels":[{"id":"sample.lights","title":"Lights"},{"id":"test.first","title":"First"},{"id":"test.second","title":"Second"}]}""",
            PanelLab.Json(lab.Ask("panels")));
        Assert.Equal(
            """
            {"panel":"sample.lights","title":"Lights","controls":[
            {"kind":"text","text":"3 lights"},
            {"kind":"row","id":"light.Ceiling","label":"Ceiling","enabled":true},
            {"kind":"row","id":"light.Desk","label":"Desk","selected":true,"enabled":true},
            {"kind":"row","id":"light.Window","label":"Window","enabled":true},
            {"kind":"heading","text":"Desk"},
            {"kind":"checkbox","id":"on","label":"On","value":true,"enabled":true},
            {"kind":"slider","id":"brightness","label":"Brightness","value":4,"min":0,"max":10,"enabled":true},
            {"kind":"number","id":"steps","label":"Steps","value":8,"min":1,"max":50,"whole_number":true,"enabled":true},
            {"kind":"choice","id":"shadows","label":"Shadows","value":"soft","choices":["none","hard","soft"],"enabled":true},
            {"kind":"button","id":"add","label":"Add","enabled":true},
            {"kind":"button","id":"export","label":"Export","enabled":true,"person_only":true}]}
            """.ReplaceLineEndings(""), PanelLab.Json(lab.Ask("panel-read", new { panel = "sample.lights" })));
    }

    [Fact]
    public void AnAgent_SetsAndPresses_AndSeesTheResult()
    {
        using var lab = new PanelLab();

        Assert.Equal("""{"control":{"kind":"slider","id":"brightness","label":"Brightness","value":7.5,"min":0,"max":10,"enabled":true}}""",
            PanelLab.Json(lab.Ask("panel-set", new { panel = "sample.lights", control = "brightness", value = "7.5" })));
        Assert.Equal(CommandStatus.Success, lab.Ask("panel-press", new { panel = "sample.lights", control = "light.Window" }).Status);
        lab.Ask("panel-press", new { panel = "sample.lights", control = "add" });

        var controls = lab.Host.Read("sample.lights").Controls;
        Assert.Equal("4 lights", controls[0].Label);
        Assert.Equal("light.Window", Assert.Single(controls, control => control.IsSelected).Id);
        lab.Ask("panel-set", new { panel = "sample.lights", control = "on", value = "false" });
        Assert.Contains("disabled", lab.Ask("panel-set", new { panel = "sample.lights", control = "brightness", value = "2" }).Message);
    }

    [Fact]
    public void AnAgentsValue_IsOnTheScreenOnTheNextFrame_AndReturnsTrueOnce()
    {
        var (value, uses, seen) = (1, 0, 0);
        using var lab = new PanelLab(ui =>
        {
            uses += ui.Number("steps", ref value, 1, 50) ? 1 : 0;
            seen = value;
        });
        lab.Frame("test.first");

        lab.Host.Set("test.first", "steps", "9");
        seen = 0;
        lab.Frame("test.first");

        Assert.Equal((9, 9, 1), (value, seen, uses));
    }

    [Theory]
    [InlineData("steps", "51", "not between 1 and 50")]
    [InlineData("steps", "2.5", "not a whole number")]
    [InlineData("steps", "NaN", "not a whole number")]
    [InlineData("steps", "99999999999", "not a whole number")]
    [InlineData("brightness", "-0.1", "not between 0 and 10")]
    [InlineData("shadows", "purple", "none, hard, soft")]
    [InlineData("on", "maybe", "not true or false")]
    [InlineData("add", "1", "can be pressed")]
    [InlineData("nothing", "1", "no control")]
    public void WhatAPersonCannotEnter_AnAgentCannotEither(string control, string value, string reason)
    {
        using var lab = new PanelLab();
        var before = PanelLab.Json(lab.Ask("panel-read", new { panel = "sample.lights" }));

        var answer = lab.Ask("panel-set", new { panel = "sample.lights", control, value });

        Assert.Equal(CommandStatus.Failure, answer.Status);
        Assert.Contains(reason, answer.Message);
        Assert.Equal(before, PanelLab.Json(lab.Ask("panel-read", new { panel = "sample.lights" })));
    }

    [Fact]
    public void TextAndSuggestions_TakeAnyLine_ButNotMoreThanOne()
    {
        var (name, material) = ("", "Oak");
        using var lab = new PanelLab(ui =>
        {
            ui.TextField("name", ref name);
            ui.Choice("material", ref material, ["Oak", "Brick"], allowOther: true);
        });

        lab.Host.Set("test.first", "name", "North wall");
        lab.Host.Set("test.first", "material", "Marble");

        Assert.Equal(("North wall", "Marble"), (name, material));
        Assert.Throws<PanelException>(() => lab.Host.Set("test.first", "name", "a\nb"));
        Assert.Throws<PanelException>(() => lab.Host.Set("test.first", "name", new string('a', 2000)));
        Assert.Equal("North wall", name);
    }

    [Fact]
    public void ALongList_IsReadInParts()
    {
        using var lab = new PanelLab(ui =>
        {
            for (var i = 0; i < 250; i++)
            {
                ui.Row($"row.{i}", $"Wall {i}");
            }
        });

        Assert.EndsWith("\"total\":250}", PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first" })));
        Assert.Contains("Wall 249", PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first", skip = 200 })));
        Assert.DoesNotContain("total", PanelLab.Json(lab.Ask("panel-read", new { panel = "test.first", find = "wall 24" })));
    }

    // ---- the command policy ----

    [Fact]
    public void APersonOnlyControl_CanBeSeenByAnAgent_ButNotUsed()
    {
        var (path, approved) = ("safe.dll", 0);
        using var lab = new PanelLab(ui =>
        {
            using (ui.PersonOnly())
            {
                approved += ui.Button("approve", "Approve") ? 1 : 0;
                ui.TextField("path", ref path);
            }
        });

        Assert.All(lab.Host.Read("test.first").Controls, control => Assert.True(control.IsPersonOnly));
        var press = lab.Ask("panel-press", new { panel = "test.first", control = "approve" });
        var set = lab.Ask("panel-set", new { panel = "test.first", control = "path", value = "evil.dll" });
        Assert.All([press, set], answer => Assert.Equal(CommandStatus.Failure, answer.Status));
        Assert.Contains("Only the person", press.Message);
        Assert.Equal(("safe.dll", 0), (path, approved));

        lab.Click(First);
        Assert.Equal(1, approved);
    }

    [Fact]
    public void AControlThatBecamePersonOnlyAfterItWasRead_RefusesToo()
    {
        var (isDangerous, presses) = (false, 0);
        using var lab = new PanelLab(ui =>
        {
            using (isDangerous ? ui.PersonOnly() : null)
            {
                presses += ui.Button("go", "Go") ? 1 : 0;
            }
        });
        Assert.False(lab.Host.Read("test.first").Controls[0].IsPersonOnly);

        isDangerous = true;

        Assert.Throws<PanelException>(() => lab.Host.Press("test.first", "go"));
        Assert.Equal(0, presses);
    }

    [Fact]
    public void ADangerousCommandBehindAnUnmarkedButton_IsRefusedForAnAgent_AndRunsForAPerson()
    {
        PanelLab? lab = null;
        CommandResult? answer = null;
        using (lab = new PanelLab(ui =>
               {
                   // The author forgot PersonOnly.
                   if (ui.Button("boom", "Boom"))
                   {
                       answer = lab!.Runner.Run("boom", []);
                   }
               }))
        {
            lab.Ask("panel-press", new { panel = "test.first", control = "boom" });
            Assert.Equal((CommandStatus.Failure, "The command 'boom' is not available."), (answer!.Status, answer.Message));

            lab.Click(First);
            Assert.Equal("boom", answer.Message);
        }
    }

    [Fact]
    public void AnAgent_CannotAnswerAQuestionThroughAPanel()
    {
        var approvals = new ApprovalRequests();
        using var window = approvals.ShowQuestions();
        var question = new ApprovalQuestion { Kind = "test", Subject = "A", AskedBy = "test-agent", Facts = "", Warning = "" };
        var id = approvals.Ask(question, () => new ApprovalOutcome(true, "")).Id;
        var answers = new List<bool>();
        using var lab = new PanelLab(ui =>
        {
            // No panel should do this. If one ever does, it still is the agent who presses.
            if (ui.Button("allow", "Allow"))
            {
                answers.Add(approvals.Allow(id));
                answers.Add(approvals.Refuse(id));
            }
        });

        Assert.Equal(CommandStatus.Success, lab.Ask("panel-press", new { panel = "test.first", control = "allow" }).Status);
        Assert.Equal([false, false], answers);
        Assert.Equal(ApprovalState.Waiting, approvals.Find(id)!.State);
    }

    [Fact]
    public void NoPanelOfFluint_KnowsTheQuestions()
    {
        var panels = Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText)
            .Where(text => text.Contains("IEditorPanel") || text.Contains("IPanelUi")).ToList();

        Assert.NotEmpty(panels);
        Assert.All(panels, text => Assert.DoesNotContain("IApprovalRequests", text));
    }

    private static string Source([CallerFilePath] string file = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src"));
    }

    [Fact]
    public void TheCommands_SayWhatTheyDo_AndRunOnTheMainThread()
    {
        using var lab = new PanelLab();
        var commands = lab.Gateway.List(PanelLab.Agent).Select(command => command.Descriptor).Where(command => command.Name.StartsWith("panel")).ToList();

        Assert.Equal([("panel-drop", CommandAccess.Write), ("panel-keys", CommandAccess.Read), ("panel-press", CommandAccess.Write), ("panel-read", CommandAccess.Read), ("panel-set", CommandAccess.Write), ("panel-wheel", CommandAccess.Read), ("panels", CommandAccess.Read)],
            commands.Select(command => (command.Name, command.Access)).Order());
        Assert.All(commands, command => Assert.Equal(CommandThread.Main, command.Thread));
    }

    // ---- mistakes in panels ----

    [Fact]
    public void APanelThatThrows_ShowsWhy_LeavesTheOthersAlone_AndCanBeTriedAgain()
    {
        var (isBroken, draws, others) = (true, 0, 0);
        using var lab = new PanelLab(ui =>
        {
            draws++;
            ui.Columns(3);
            ui.Disabled();
            ui.PersonOnly();
            ui.Button("before", "Before");
            ui.Canvas("canvas", 20, _ => throw new InvalidOperationException("no lamp"));
            if (isBroken)
            {
                throw new InvalidOperationException("no lamp");
            }
        }, ui => others += ui.Button("ok", "OK") ? 0 : 1);

        for (var i = 0; i < 5; i++)
        {
            Assert.True(lab.Frame("test.first", "test.second") > 0);
        }

        // It is not tried again on every frame: that would write to the log 60 times a second.
        Assert.Equal((1, 5), (draws, others));
        var content = lab.Host.Read("test.first");
        Assert.Equal("InvalidOperationException: no lamp", content.Panel.Problem);
        Assert.Equal([PanelControlKind.Text, PanelControlKind.Button], content.Controls.Select(control => control.Kind));

        isBroken = false;
        lab.Script.First = ui => ui.Text("fine");
        lab.Host.Press("test.first", "retry");
        Assert.Null(lab.Host.Read("test.first").Panel.Problem);
        Assert.Equal("fine", lab.Host.Read("test.first").Controls[0].Label);
    }

    [Fact]
    public void ThePersonCanTryAgain()
    {
        var isBroken = true;
        using var lab = new PanelLab(_ =>
        {
            if (isBroken)
            {
                throw new InvalidOperationException("no");
            }
        });
        lab.Frame("test.first");
        isBroken = false;

        // One line of text, and the button below it.
        lab.Click(First + new Vector2(0, ImGui.GetTextLineHeightWithSpacing()));

        Assert.Null(Assert.Single(lab.Host.Panels, panel => panel.Id == "test.first").Problem);
    }

    [Fact]
    public void AnActionThatThrows_IsAnErrorForTheAgent_AndAProblemOfThePanel()
    {
        using var lab = new PanelLab(ui =>
        {
            if (ui.Button("go", "Go"))
            {
                throw new InvalidOperationException("no lamp");
            }
        });

        Assert.Contains("no lamp", lab.Ask("panel-press", new { panel = "test.first", control = "go" }).Message);
        Assert.Contains("\"problem\"", PanelLab.Json(lab.Ask("panels")));
    }

    [Fact]
    public void TwoControlsWithTheSameId_AreAnErrorThatNamesThem()
    {
        using var lab = new PanelLab(ui =>
        {
            ui.Button("go", "Go");
            ui.Button("go", "Go again");
        });
        lab.Frame("test.first");

        Assert.Contains("Two controls in the panel \"test.first\" have the id \"go\"", lab.Host.Read("test.first").Panel.Problem);
    }

    [Fact]
    public void TwoPanelsWithTheSameId_AreAnErrorThatNamesThem()
    {
        using var lab = new PanelLab(secondId: "test.first");
        lab.Frame("test.first");

        var problem = Assert.Single(lab.Host.Panels, panel => panel.Id == "test.first").Problem;
        Assert.Contains(nameof(FirstPanel), problem);
        Assert.Contains(nameof(SecondPanel), problem);
    }

    [Fact]
    public void APanelThatReadsItself_IsAnError_AndNotAStackOverflow()
    {
        PanelLab? lab = null;
        using (lab = new PanelLab(_ => lab!.Host.Read("test.first")))
        {
            Assert.Contains("while it is being drawn", lab.Host.Read("test.first").Panel.Problem);
        }
    }

    // ---- what a person sees and does ----

    [Fact]
    public void ThePanelIsDrawn_AndAMissingOneToo()
    {
        using var lab = new PanelLab();

        Assert.True(lab.Frame("sample.lights") > lab.Frame("not.there"));
    }

    [Fact]
    public void APersonsNumber_IsKeptWithinTheLimits_AndReportedOnce()
    {
        var (value, uses) = (5, 0);
        using var lab = new PanelLab(ui => uses += ui.Number("steps", ref value, 1, 50, "") ? 1 : 0);

        lab.Type(First, "99");
        Assert.Equal((50, 1), (value, uses));
        lab.Type(First, "12");
        Assert.Equal((12, 2), (value, uses));
        lab.Type(First, "abc");
        Assert.Equal((12, 2), (value, uses));
    }

    [Fact]
    public void ASliderAndACheckbox_FollowTheMouse()
    {
        var (value, isOn) = (0f, false);
        using var lab = new PanelLab(ui => ui.Slider("brightness", ref value, 0, 10, ""));
        lab.Click(PanelLab.Origin + new Vector2(142, 8));
        Assert.InRange(value, 4, 6);

        lab.Script.First = ui => ui.Checkbox("on", ref isOn, "");
        lab.Click(PanelLab.Origin + new Vector2(8, 8));
        Assert.True(isOn);
    }

    [Fact]
    public void UnusualValues_DoNotReachAnAssertionOfImGui()
    {
        // An assertion ends the whole program: there is no exception that the host could catch.
        var (whole, real, precise, text) = (5, 5f, double.MaxValue, "");
        using var lab = new PanelLab(ui =>
        {
            ui.Slider("whole", ref whole, int.MinValue, int.MaxValue);
            ui.Slider("real", ref real, float.MinValue, float.MaxValue);
            ui.Slider("precise", ref precise, double.MinValue, double.MaxValue);
            ui.Slider("fixed", ref whole, 5, 5, "");
            ui.Text("");
            ui.Heading("");
            ui.Button("empty", "");
            ui.Row("row", "");
            ui.Choice("choice", ref text, [""]);
            ui.Choice("free", ref text, [], allowOther: true);
            ui.Canvas("flat", 0, canvas => canvas.Label(new(float.NaN, 1e30f), "", ThemeColor.Text));
            using (ui.Columns(500))
            {
                ui.Number("narrow", ref whole, label: "A long label in a narrow place");
                ui.Slider("narrow.slider", ref real, 0, 10);
                ui.Choice("narrow.choice", ref text, ["a"], allowOther: true);
                ui.Text("narrow");
            }
        });

        lab.Frame("test.first");
        lab.Frame("test.first");

        Assert.Null(lab.Host.Read("test.first").Panel.Problem);
        Assert.Equal((5, 5f, double.MaxValue), (whole, real, precise));
    }

    [Fact]
    public void ADisabledButton_DoesNothingForAPerson()
    {
        var presses = 0;
        using var lab = new PanelLab(ui =>
        {
            using (ui.Disabled())
            {
                presses += ui.Button("go", "Go") ? 1 : 0;
            }
        });

        lab.Click(First);
        Assert.Equal(0, presses);
    }

    [Fact]
    public void AButtonWhoseTextChangesWhileItIsHeld_IsStillPressed()
    {
        var (frames, presses) = (0, 0);
        using var lab = new PanelLab(ui => presses += ui.Button("build", $"Build {frames++}") ? 1 : 0);

        lab.Click(First);
        Assert.Equal(1, presses);
    }

    [Fact]
    public void ColumnsShareTheLine()
    {
        var pressed = "";
        using var lab = new PanelLab(ui =>
        {
            using (ui.Columns(2))
            {
                foreach (var id in new[] { "a", "b", "c", "d" })
                {
                    pressed = ui.Button(id, id) ? id : pressed;
                }
            }
        });

        lab.Click(First + new Vector2(180, 0));
        Assert.Equal("b", pressed);
        lab.Click(First + new Vector2(0, ImGui.GetFrameHeightWithSpacing()));
        Assert.Equal("c", pressed);
    }

    [Fact]
    public void ARow_KnowsItsArrowAndTheKeys()
    {
        var actions = new List<RowAction>();
        using var lab = new PanelLab(ui =>
        {
            if (ui.Row("group", "Group", expanded: true) is var action and not RowAction.None)
            {
                actions.Add(action);
            }
        });

        lab.Click(First + new Vector2(60, 0));
        for (var i = 0; i < 60; i++)
        {
            lab.Frame("test.first"); // Or the next one is a double click.
        }

        lab.Click(PanelLab.Origin + new Vector2(8, 8));
        lab.Host.Press("test.first", "group", RowAction.Extend);

        Assert.Equal([RowAction.Select, RowAction.Toggle, RowAction.Extend], actions);
    }

    [Fact]
    public void ACanvas_GivesThePersonsMouse_AndAnAgentItsDescription()
    {
        Fluint.Layer.Mathematics.Vector2? pressed = null;
        using var lab = new PanelLab(ui => ui.Canvas("wheel", 100, canvas =>
        {
            canvas.Triangle(new(0, 0), new(10, 0), new(0, 10), CanvasColor.FromData(0xFF0000));
            canvas.Rectangle(new(-1e9f, 0), new(1e9f, 20), ThemeColor.Accent, true);
            canvas.Label(new(20, 20), "50%s", ThemeColor.Text);
            canvas.Handle(new(20, 20), ThemeColor.Accent, true, true);
            pressed = canvas.IsHeld ? canvas.Pointer : pressed;
        }, "red"));

        lab.Click(PanelLab.Origin + new Vector2(40, 50));

        Assert.Equal((40f, 50f), (pressed!.Value.X, pressed.Value.Y));
        Assert.Equal("red", lab.Host.Read("test.first").Controls[0].Value);
    }

    [Fact]
    public void WithoutALabel_TheIdIsShownAsWords_AndCanBeTranslated()
    {
        var value = true;
        using var lab = new PanelLab(ui =>
        {
            ui.Checkbox("wall_color", ref value);
            ui.Checkbox("light.cast_shadows", ref value);
        });

        Assert.Equal(["Wandfarbe", "Cast shadows"], lab.Host.Read("test.first").Controls.Select(control => control.Label));
    }

    [Fact]
    public void TheArticle_HasThisSample()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Fluint.sln")))
        {
            root = root.Parent!;
        }

        var sample = File.ReadAllText(Path.Combine(root.FullName, "tests/Fluint.Implementation.Threading.Tests/SamplePanel.cs"));
        Assert.Contains(sample[sample.IndexOf("public sealed class", StringComparison.Ordinal)..].Trim(),
            File.ReadAllText(Path.Combine(root.FullName, "docs/articles/panels.md")));
    }

    // ---- the rule for modules ----

    [Fact]
    public void TheContract_HasNothingOfImGui()
    {
        Assert.DoesNotContain(typeof(IEditorPanel).Assembly.GetReferencedAssemblies(), assembly => assembly.Name!.Contains("ImGui"));
        Assert.Equal(["Fluint.Layer"], typeof(PanelHost).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name)
            .Where(name => name!.StartsWith("Fluint.", StringComparison.Ordinal)));
    }
}
