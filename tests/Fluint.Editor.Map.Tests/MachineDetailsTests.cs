//
// MachineDetailsTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using System.Text.RegularExpressions;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.UI.Panels;
using Fluint.Machines.Editor;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>How strong a motor is and what it gives, in the panel "Details".</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class MachineDetailsTests : IDisposable
{
    private const string Details = "map.details";

    private readonly WindowLab _lab = new(more: [typeof(JointDetails), typeof(AirDetails), typeof(MachinePanel)]);

    // An arm of 4 m and 4 tons that lies level and turns about its left end.
    public MachineDetailsTests()
    {
        Do(new { op = "create_box", name = "arm", min = new V3(0, 2, 0), max = new V3(4, 3, 1) });
        Do(new { op = "create_joint", kind = "hinge", name = "shoulder", part = "arm", at = new V3(0, 2.5f, 0), axis = new V3(0, 0, 1), speed = 5 });
        _lab.Map.Session.Selection = LevelSelection.Of(Id);
        _lab.Frame(2);
    }

    private LevelDocument Document => _lab.Map.Session.Document;

    private Layer.Ecs.StableId Id => Document.IdOf(Document.FindByName("shoulder").Single());

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Fact]
    public void AMotorGetsALimitInDetails_AndOnlyThenTheRestIsThere()
    {
        Assert.DoesNotContain(Controls(Details), control => control.Id!.StartsWith("friction.", StringComparison.Ordinal));
        Set("strongest.", "100000");
        Assert.True(Document.Registry.TryGet<Motor>(Document.FindByName("shoulder").Single(), out var motor));
        Assert.Equal(new Motor(5, 100000), motor);

        Set("friction.", "2");
        Set("damping.", "0.5");
        Assert.True(Document.Registry.TryGet<JointResistance>(Document.FindByName("shoulder").Single(), out var resistance));
        Assert.Equal(new JointResistance(2, 0.5f), resistance);
    }

    [Fact]
    public void KeysAreGivenChangedAndTakenAwayInDetails()
    {
        var joint = Document.FindByName("shoulder").Single();
        Press("keys.");
        Assert.Equal(["W 5", "S -5"], Keys());
        Set("key.value.0.", "12");
        Set("key.1.", "Down");
        Assert.Equal(["Down -5", "W 12"], Keys().Order(StringComparer.Ordinal));
        Press("key.add.");
        Assert.Equal(3, Keys().Count);
        for (var i = 0; i < 3; i++)
        {
            Press("key.remove.0.");
        }

        Assert.False(Document.Registry.Has<JointKeys>(joint));

        List<string> Keys()
        {
            return [.. Document.Registry.Get<JointKeys>(joint).Items.Select(key => $"{Layer.Input.KeyNames.Of(key.Key)} {key.Value}")];
        }
    }

    [Fact]
    public void WhileItRuns_ItSaysWhatTheMotorGives()
    {
        Set("strongest.", "100000");
        Assert.DoesNotContain("The motor gives", TextOf(Details));
        _lab.Packet.GetSingleton<ILevelRunner>().RunTo(Document, 0.5);
        _lab.Frame(2);

        var reading = _lab.Packet.GetSingleton<IMachines>().Read(Document, Id);
        Assert.InRange(reading.MotorForce!.Value, 1, 100000);
        Near([reading.MotorForce.Value, reading.MostMotorForce!.Value], @"The motor gives ([\d.]+) N·m, at most ([\d.]+) N·m so far", TextOf(Details));
        _lab.Layout.Open("machine", "You");
        _lab.Frame(4);
        Assert.Contains("shoulder", TextOf("machine"));
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
        Near([reading.LoadInNewtons!.Value], @"The joint holds ([\d.]+) N", TextOf(Details));
    }

    [Fact]
    public void WithNothingSelectedTheLevelCanGetAir()
    {
        Assert.DoesNotContain(Controls(Details), control => control.Id == "air");
        _lab.Map.Session.Selection = LevelSelection.Empty;
        _lab.Frame(2);
        Assert.DoesNotContain(Controls(Details), control => control.Id!.StartsWith("air.", StringComparison.Ordinal));
        Set("air", "true");
        Assert.Equal(Air.Usual, Document.Air);
        Set("air.density", "0.5");
        Set("air.wind", "4");
        Assert.True((Document.Air!.Value.Wind - new V3(4, 0, 0)).Length() < 1e-4, $"{Document.Air}");
        // To the north, as on a map.
        Set("air.to", "0");
        Assert.True((Document.Air!.Value.Wind - new V3(0, 0, -4)).Length() < 1e-4, $"{Document.Air}");
        Set("air.gust", "3");
        Set("air.every", "9");
        Assert.Equal((0.5f, 3f, 9f), (Document.Air!.Value.Density, Document.Air.Value.Gust, Document.Air.Value.Every));
        // What is shown of it belongs to the person and not to the level.
        var before = Document.Revision;
        Set("air.arrows", "true");
        Set("air.smoke", "true");
        Assert.Equal(AirMarks.Arrows | AirMarks.Smoke, _lab.Map.State.Air);
        Set("air.arrows", "false");
        Set("air.colours", "true");
        Assert.Equal((AirMarks.Colours | AirMarks.Smoke, before), (_lab.Map.State.Air, Document.Revision));
        Set("air", "false");
        Assert.Null(Document.Air);
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
    }

    [Fact]
    public void ASpringAndAMotorThatLetsGoAreInDetails()
    {
        Assert.DoesNotContain(Controls(Details), control => control.Id!.StartsWith("stiffness.", StringComparison.Ordinal));
        Set("strongest.", "100000");
        Set("lets_go.", "4");
        Set("spring.", "true");
        Set("stiffness.", "500");
        Set("relaxed.", "20");
        Assert.True(Document.Registry.TryGet<Motor>(Document.FindByName("shoulder").Single(), out var motor));
        Assert.Equal(new Motor(5, 100000, 4), motor);
        Assert.True(Document.Registry.TryGet<JointSpring>(Document.FindByName("shoulder").Single(), out var spring));
        Assert.Equal(new JointSpring(500, 20), spring);
        Assert.Contains("The whole machine feels its weight", TextOf(Details));

        _lab.Packet.GetSingleton<ILevelRunner>().RunTo(Document, 0.5);
        _lab.Layout.Open("machine", "You");
        _lab.Frame(4);
        Assert.Contains("The motor has let go", TextOf(Details));
        Assert.Matches(@"The spring gives -?[\d.]+ N·m", TextOf(Details));
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
        Set("spring.", "false");
        Assert.False(Document.Registry.Has<JointSpring>(Document.FindByName("shoulder").Single()));
    }

    [Fact]
    public void ACamSaysWhetherItTouches_AndThatItCannotLiftOffWithoutWeight()
    {
        Do(new { op = "create_cylinder", name = "cam", min = new V3(9, -1, 0), max = new V3(11, 1, 1), axis = "z", sides = 64 });
        Do(new { op = "create_box", name = "plate", min = new V3(9, 1, 0), max = new V3(11, 1.2f, 1) });
        Do(new { op = "create_joint", kind = "hinge", name = "shaft", part = "cam", at = new V3(9.8f, 0, 0.5f), axis = new V3(0, 0, 1), speed = 100 });
        Do(new { op = "create_joint", kind = "slider", name = "slide", part = "plate", axis = new V3(0, 1, 0) });
        Do(new { op = "create_joint", kind = "cam", name = "ride", part = "plate", on = "cam" });
        _lab.Map.Session.Selection = LevelSelection.Of(Document.IdOf(Document.FindByName("ride").Single()));
        var runner = _lab.Packet.GetSingleton<ILevelRunner>();
        runner.RunTo(Document, 0.1);
        _lab.Layout.Open("machine", "You");
        _lab.Frame(4);
        Assert.Contains("cannot lift off, because this machine does not feel its weight", TextOf(Details));

        // On a spring it feels its weight, and at 100 turns a minute that and a weak spring are not enough: 0.2 m beside the middle it takes 67.
        runner.Stop(Document);
        Do(new { op = "set_joint", joint = "slide", stiffness = 10 });
        runner.RunTo(Document, 0.02);
        _lab.Frame(4);
        Assert.Matches(@"It touches, and is pushed with [\d.]+ k?N", TextOf(Details));
        runner.RunTo(Document, 0.4);
        _lab.Frame(4);
        Assert.Matches(@"It has lifted off by [\d.]+ m?m", TextOf(Details));
        Assert.Contains("ride", TextOf("machine"));
        Assert.All(_lab.Panels.Panels, panel => Assert.Null(panel.Problem));
    }

    private static void Near(double[] expected, string pattern, string text)
    {
        var match = Regex.Match(text, pattern);
        Assert.True(match.Success, text);
        Assert.All(expected.Index(), one => Assert.Equal(one.Item, double.Parse(match.Groups[one.Index + 1].Value, CultureInfo.InvariantCulture), 0.6));
    }

    private void Do(object request)
    {
        var result = _lab.Map.Editor.ExecuteJson(_lab.Map.Session, LevelJson.Serialize(request));
        Assert.True(result.Ok, result.Error?.Message);
    }

    private IEnumerable<PanelControl> Controls(string panel)
    {
        return _lab.Panels.Read(panel).Controls.Where(control => control.Id != null);
    }

    private string TextOf(string panel)
    {
        return string.Join('\n', _lab.Panels.Read(panel).Controls.Select(control => $"{control.Label} {control.Value}"));
    }

    private void Press(string start)
    {
        var id = Controls(Details).Single(control => control.Id!.StartsWith(start, StringComparison.Ordinal)).Id;
        var answer = _lab.Ask("panel-press", new { panel = Details, control = id });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(2);
    }

    private void Set(string start, string value)
    {
        // The whole name when there is one ("air" next to "air.density"), or how it starts.
        var controls = Controls(Details).ToArray();
        var id = (controls.SingleOrDefault(control => control.Id == start)
            ?? controls.Single(control => control.Id!.StartsWith(start, StringComparison.Ordinal))).Id;
        var answer = _lab.Ask("panel-set", new { panel = Details, control = id, value });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(2);
    }
}
