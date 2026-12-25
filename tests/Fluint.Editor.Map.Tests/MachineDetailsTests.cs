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

    private readonly WindowLab _lab = new(more: [typeof(JointDetails), typeof(MachinePanel)]);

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

    private void Set(string start, string value)
    {
        var id = Controls(Details).Single(control => control.Id!.StartsWith(start, StringComparison.Ordinal)).Id;
        var answer = _lab.Ask("panel-set", new { panel = Details, control = id, value });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(2);
    }
}
