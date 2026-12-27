//
// ScriptWindowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V2 = Fluint.Layer.Mathematics.Vector2;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>The script panel in the whole window: its key, its files, the one Details panel, the wheel, and a run that one looks at.</summary>
[Collection("ImGui")]
public sealed class ScriptWindowTests : IDisposable
{
    private const string Path = "scripts/heat.script";
    private readonly WindowLab _lab = new(commander: true, workspace: "views");

    private MapController Map => _lab.Map;

    private ScriptView View => _lab.Workspace.Scripts.View;

    public void Dispose()
    {
        _lab.Dispose();
    }

    private void Open()
    {
        _lab.Project.Write(Path, Encoding.UTF8.GetBytes("""
                                                       {"fluint_script":1,"grid":{"size":[8,1,8],"cell":1,"at":[0,0,0]}}
                                                       {"variable":"Heat","type":"whole","per":"cell"}
                                                       {"name":"each","box":"every-cell","at":[0,0],"then":"rise"}
                                                       {"name":"now","box":"get:Heat","at":[0,120]}
                                                       {"name":"rise","box":"set:Heat","at":[240,0],"from":{"to":"more"}}
                                                       {"name":"more","box":"plus","at":[120,160],"from":{"a":"now"},"set":{"b":1}}
                                                       """));
        Assert.Equal(Layer.Commands.CommandStatus.Success, _lab.Ask("script-open", new { script = "heat" }).Status);
        _lab.Frame(10);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
    }

    private string Details()
    {
        var read = _lab.Panels.Read("map.details");
        return string.Join('\n', read.Controls.Select(control => $"{control.Id} {control.Label} {control.Value}"));
    }

    [Fact]
    public void ItsKeyOpensTheScriptPanel()
    {
        Assert.False(_lab.Layout.IsOpen("script"));
        _lab.Input.Press(Key.LeftControl);
        _lab.Input.Press(Key.D4);
        _lab.Frame(3);
        _lab.Input.Release(Key.D4);
        _lab.Input.Release(Key.LeftControl);
        _lab.Frame(6);
        Assert.True(_lab.Layout.IsInFront("script"));
    }

    [Fact]
    public void ItsKeysAreItsOwnWhileItHasTheKeyboard_AndOnlyThoseOfTheWindowBesides()
    {
        Open();
        _lab.Panels.Press("script", "drawing.more");
        _lab.Frame(3);
        var now = _lab.Panels.ActionsOf("script");
        Assert.Empty(new KeyMapContent(now).Clashes);
        var duplicate = now.Single(action => action.Title == "Duplicate" && action.Keys.Count > 0);
        Assert.Equal(("script.duplicate", $"{CommandKey.Name}+D", "Q D"), (duplicate.Id, duplicate.Keys.Single().Name, string.Join(' ', duplicate.OnWheel.Select(stroke => stroke.Name))));
        Assert.Equal(["Delete", "Backspace", "X"], now.Single(action => action.Id == "script.delete").Keys.Select(stroke => stroke.Name));
        Assert.Equal("Space", now.Single(action => action.Id == "script.add").Keys.Single().Name);
        // G moves nothing here, but the window still opens its panels and saves.
        Assert.DoesNotContain(now, action => action.Keys.Any(stroke => stroke.Name == "G"));
        Assert.All(["save", "panel.script", "search", "keys"], id => Assert.NotEmpty(now.Single(action => action.Id == id).Keys));
        now.Single(action => action.Id == "script.select_nothing").Run!();
        Assert.Empty(View.Drawing!.Selected);
    }

    [Fact]
    public void AnOldFlowInTheFilesBecomesAScriptWhenItIsOpened()
    {
        _lab.Project.Write("flows/old.flow", Encoding.UTF8.GetBytes("""
                                                                  {"fluint_flow":1}
                                                                  {"name":"start","box":"start","at":[0,0],"to":{"out":["red.when"]}}
                                                                  {"name":"red","box":"find","at":[200,0],"set":{"material":"red"}}
                                                                  """));
        _lab.Panels.Set("map.files", "kind", "Scripts");
        Patient.Until(() => _lab.Panels.Read("map.files").Controls.Any(control => control.Id == "file.flows/old.flow"), () => _lab.Frame());
        var file = Assert.Single(_lab.Panels.Read("map.files").Controls, control => control.Id == "file.flows/old.flow");
        Assert.Contains("(old)", file.Label);
        _lab.Panels.Press("map.files", "file.flows/old.flow", Layer.UI.Panels.RowAction.Activate);
        Patient.Until(() => _lab.Project.Find("scripts/old.script") != null, () => _lab.Frame());
        Assert.NotNull(_lab.Project.Find("flows/old.flow"));
    }

    [Fact]
    public void ThereIsOneDetailsPanelForBoxesAndObjects()
    {
        Assert.NotNull(Map.ExecuteJson("""{"op":"create_box","name":"floor","min":[0,-1,0],"max":[8,0,8]}"""));
        Open();
        _lab.Panels.Press("script", "drawing.more");
        _lab.Frame(3);
        Assert.Contains("more", View.Drawing!.Selected);
        Assert.Contains("name.more", Details());

        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(Map.Document.FindByName("floor").Single()));
        _lab.Frame(3);
        Assert.Contains("size.", Details());

        _lab.Panels.Press("script", "drawing.rise");
        _lab.Frame(3);
        Assert.DoesNotContain("size.", Details());

        // Whoever takes a tool wants to see what it will build.
        Map.State.Tool = "block";
        _lab.Frame(3);
        Assert.Contains("shape", Details());
    }

    [Fact]
    public void AVariableAndTheGridAreSharedFromTheDetails()
    {
        Open();
        Set("grid.name.", "ground");
        Assert.Equal(("ground", 8), (Script().GridName, Script().Grid!.East));
        Set("grid.brings.", "false");
        Assert.Equal(("ground", null), (Script().GridName, Script().Grid));
        Assert.DoesNotContain("grid.size.", Details());

        _lab.Panels.Press("script", "variable.Heat");
        _lab.Frame(3);
        Set("variable.shared.", "true");
        Assert.True(Assert.Single(Script().Variables) is { IsShared: true, Per: ScriptPer.Cell });
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));

        ScriptDocument Script()
        {
            return _lab.Packet.GetSingleton<IScriptEditor>().Look(Path).Script;
        }

        void Set(string control, string value)
        {
            _lab.Panels.Set("map.details", _lab.Panels.Read("map.details").Controls.First(one => one.Id?.StartsWith(control, StringComparison.Ordinal) == true).Id!, value);
            _lab.Frame(3);
        }
    }

    [Fact]
    public void AMaterialIsOpenedLikeEveryScript_ButIsNotPlayed()
    {
        const string rust = "materials/rust.script";
        _lab.Project.Write(rust, Encoding.UTF8.GetBytes("""
                                                       {"fluint_script":1}
                                                       {"name":"surface","box":"surface","set":{"color":"#ff0000"},"at":[0,0]}
                                                       """));
        Assert.Equal(Layer.Commands.CommandStatus.Success, _lab.Ask("script-open", new { script = rust }).Status);
        _lab.Frame(10);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
        Assert.DoesNotContain(_lab.Panels.Read("script").Controls, control => control.Id?.StartsWith("run.", StringComparison.Ordinal) == true);
        Assert.DoesNotContain("beat", Details());

        // What is changed there is the material a moment later.
        var materials = _lab.Packet.GetSingleton<Layer.Levels.Materials.IMaterialScripts>();
        var before = materials.Load("rust")!.Average;
        _lab.Packet.GetSingleton<IScriptEditor>().Change(rust, [new SetScriptBox("surface", PropertyMap.Empty.With("color", "\"#0000ff\""))], "You");
        Assert.NotEqual(before, materials.Load("rust")!.Average);
    }

    [Fact]
    public void ARunShowsWhatHappensInTheCellThatIsClicked()
    {
        Assert.NotNull(Map.ExecuteJson("""{"op":"create_box","name":"floor","min":[0,-1,0],"max":[8,0,8]}"""));
        Open();
        _lab.Click(_lab.On(LevelView.Perspective, new V3(5.5f, 0, 2.5f)));
        Assert.Equal((5, 2), ((int)_lab.Workspace.Selection.Place!.Value.X, (int)_lab.Workspace.Selection.Place!.Value.Z));
        // A run answers the last question, so this has to be the one that the panel asks.
        Assert.True(Map.Document.Registry.TryGetEntity(Map.Session.Selection.Objects.Single(), out var floor));
        var watch = new ScriptWatch(Map.Document.BoundsOf(floor), _lab.Workspace.Selection.Place!.Value);
        _lab.Panels.Press("script", "run.step");
        Patient.Until(() =>
        {
            _lab.Frame();
            _lab.Panels.Press("script", "run.step");
            return _lab.Packet.GetSingleton<IScriptRunner>().Watch(Map.Document, watch) is { Ways.Count: 1 };
        });
        _lab.Frame(5);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
        _lab.Panels.Press("script", "run.stop");
    }

    [Fact]
    public void AScriptOnAnObject_OpensFromItsDetails_AndPlaysWithTheLevel()
    {
        _lab.Project.Write("scripts/lift.script", Encoding.UTF8.GetBytes("""
                                                                         {"fluint_script":1,"beat":0.1}
                                                                         {"variable":"By","type":"number","default":1,"setting":true}
                                                                         {"name":"beat","box":"beat","then":"up","at":[0,0]}
                                                                         {"name":"itself","box":"own-block","at":[0,80]}
                                                                         {"name":"by","box":"get:By","at":[0,160]}
                                                                         {"name":"higher","box":"go","from":{"from":"itself","up":"by"},"at":[160,80]}
                                                                         {"name":"up","box":"move-block","from":{"block":"itself","to":"higher"},"at":[320,0]}
                                                                         """));
        Assert.NotNull(Map.ExecuteJson("""[{"op":"create_box","name":"one","min":[0,0,0],"max":[1,1,1]},{"op":"create_box","name":"two","min":[3,0,0],"max":[4,1,1]},{"op":"add_script","script":"lift","objects":["one"]},{"op":"add_script","script":"lift","objects":["two"],"settings":{"By":5}}]"""));
        var two = Map.Document.FindByName("two").Single();
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(two));
        _lab.Frame(6);
        var open = _lab.Panels.Read("map.details").Controls.Single(control => control.Id?.StartsWith("script.open.", StringComparison.Ordinal) == true);
        _lab.Panels.Press("map.details", open.Id!);
        _lab.Frame(10);
        Assert.Equal("scripts/lift.script", View.Place?.Path);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));

        // Nothing is built into the level: its own clock runs. What is shown belongs to the object that is selected.
        for (var i = 0; i < 3; i++)
        {
            _lab.Panels.Press("script", "run.step");
            _lab.Frame(2);
        }

        Assert.Equal((MotionState.Paused, 0), (Map.Document.Motion.State, _lab.Packet.GetSingleton<Layer.Playing.IRunPlayer>().GetAll(Map.Document).Count));
        var trace = Assert.IsType<ScriptTrace>(_lab.Packet.GetSingleton<ILevelScripts>().Watch(Map.Document, "scripts/lift.script", Map.Document.IdOf(two),
            new ScriptWatch(Map.Document.BoundsOf(two), Map.Document.BoundsOf(two)!.Value.Center)));
        Assert.Equal("5", trace.Values[("by", "value")]);
        Assert.Contains(("beat", ""), trace.Ways);
        _lab.Panels.Press("script", "run.stop");
        Assert.Equal(MotionState.Stopped, Map.Document.Motion.State);
    }

    [Fact]
    public void AScriptIsAddedAndRemovedInTheDetailsOfAnObject()
    {
        _lab.Project.Write(Path, Encoding.UTF8.GetBytes("""{"fluint_script":1,"beat":0.1}"""));
        Assert.NotNull(Map.ExecuteJson("""{"op":"create_box","name":"one","min":[0,0,0],"max":[1,1,1]}"""));
        var one = Map.Document.FindByName("one").Single();
        Map.Session.Selection = LevelSelection.Of(Map.Document.IdOf(one));
        _lab.Frame(6);

        _lab.Panels.Set("map.details", Control("script.add."), "heat");
        _lab.Frame(2);
        Assert.True(Map.Document.Registry.TryGet<ObjectScripts>(one, out var scripts), Map.Message.Text);
        Assert.Equal(Path, Assert.Single(scripts.Items).Path);

        _lab.Panels.Press("map.details", Control("script.remove."));
        _lab.Frame(2);
        Assert.False(Map.Document.Registry.TryGet(one, out scripts) && scripts.Items.Length > 0, Map.Message.Text);

        string Control(string start)
        {
            return _lab.Panels.Read("map.details").Controls.Single(control => control.Id?.StartsWith(start, StringComparison.Ordinal) == true).Id!;
        }
    }

    [Fact]
    public void ADrawingStaysInSightWhenAPanelTakesSomeOfItsSpace()
    {
        Open();
        var before = View.Drawing!.Size.X;
        Assert.Equal(Layer.Commands.CommandStatus.Success, _lab.Ask("panel-open", new { panel = "map.details" }).Status);
        _lab.Frame(6);
        Assert.True(View.Drawing.Size.X < before);
        Assert.True(View.Drawing.ToScreen(new V2(0, 0)).X > 0);

        // But not once the person looks at something.
        View.Drawing.Center = new V2(100, 100);
        _lab.Ask("panel-close", new { panel = "map.details" });
        _lab.Frame(6);
        Assert.Equal(new V2(100, 100), View.Drawing.Center);
    }

    [Fact]
    public void TheWheelAddsABoxWhereTheMouseIs()
    {
        Open();
        var host = _lab.Panels;
        Assert.Equal(["if", "for-each", "set", "get", "maths", "call", "event", "search"], host.WheelOf("script").Ring.Select(slice => slice.Id));
        View.Drawing!.Pointer = new V2(300, 200);
        host.WheelOf("script").Ring.First(slice => slice.Id == "if").Run!();
        _lab.Frame(3);
        var added = _lab.Packet.GetSingleton<IScriptEditor>().Look(Path).Script.Boxes.Single(box => box.Kind == "if");
        Assert.Equal(new V2(300, 200), added.Position);
        Assert.Equal([added.Name], View.Drawing.Selected);
        Assert.Equal(["disconnect", "duplicate", "comment", "gather", "delete"], host.WheelOf("script").Ring.Select(slice => slice.Id));
        host.WheelOf("script").Ring.First(slice => slice.Id == "delete").Run!();
        Assert.DoesNotContain(_lab.Packet.GetSingleton<IScriptEditor>().Look(Path).Script.Boxes, box => box.Kind == "if");
        _lab.Frame(3);

        // One that opens a list shows only what belongs there.
        host.WheelOf("script").Ring.First(slice => slice.Id == "get").Run!();
        _lab.Frame(3);
        Assert.True(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup));
    }
}
