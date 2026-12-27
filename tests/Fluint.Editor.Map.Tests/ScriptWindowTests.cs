//
// ScriptWindowTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Xunit;
using V2 = Fluint.Layer.Mathematics.Vector2;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>The script panel in the whole window: its key, its files, the one Details panel, and the wheel.</summary>
[Collection("ImGui")]
public sealed class ScriptWindowTests : IDisposable
{
    private const string Path = "materials/heat.script";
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
                                                       {"fluint_script":1}
                                                       {"variable":"Heat","type":"number","default":0.5,"setting":true}
                                                       {"name":"now","box":"get:Heat","at":[0,120]}
                                                       {"name":"more","box":"plus","at":[120,160],"from":{"a":"now"},"set":{"b":0.1}}
                                                       {"name":"surface","box":"surface","at":[240,0],"from":{"roughness":"more"}}
                                                       """));
        Assert.Equal(Layer.Commands.CommandStatus.Success, _lab.Ask("script-open", new { script = Path }).Status);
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

        _lab.Panels.Press("script", "drawing.surface");
        _lab.Frame(3);
        Assert.DoesNotContain("size.", Details());

        // Whoever takes a tool wants to see what it will build.
        Map.State.Tool = "block";
        _lab.Frame(3);
        Assert.Contains("shape", Details());
    }

    [Fact]
    public void WhatIsChangedThereIsTheMaterialAMomentLater()
    {
        const string rust = "materials/rust.script";
        _lab.Project.Write(rust, Encoding.UTF8.GetBytes("""
                                                       {"fluint_script":1}
                                                       {"name":"surface","box":"surface","set":{"color":"#ff0000"},"at":[0,0]}
                                                       """));
        Assert.Equal(Layer.Commands.CommandStatus.Success, _lab.Ask("script-open", new { script = rust }).Status);
        _lab.Frame(10);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
        var materials = _lab.Packet.GetSingleton<Layer.Levels.Materials.IMaterialScripts>();
        var before = materials.Load("rust")!.Average;
        _lab.Packet.GetSingleton<IScriptEditor>().Change(rust, [new SetScriptBox("surface", PropertyMap.Empty.With("color", "\"#0000ff\""))], "You");
        Assert.NotEqual(before, materials.Load("rust")!.Average);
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
        Assert.Equal(["if", "repeat", "set", "get", "maths", "call", "search"], host.WheelOf("script").Ring.Select(slice => slice.Id));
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
