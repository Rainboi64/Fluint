//
// MachineSwitchTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Globalization;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.UI.Panels;
using Fluint.Machines.Editor;
using Xunit;
using V3 = Fluint.Layer.Mathematics.Vector3;

namespace Fluint.Editor.Map.Tests;

/// <summary>Every switch that the machines have in the panel "Details", clicked on and off: the level has to do what it says.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public sealed class MachineSwitchTests : IDisposable
{
    private const string Details = "map.details";

    private readonly WindowLab _lab = new(more: [typeof(JointDetails), typeof(LooseDetails), typeof(MachinePanel)]);

    public MachineSwitchTests()
    {
        Do(new { op = "create_box", name = "arm", min = new V3(0, 2, 0), max = new V3(4, 3, 1) });
        Do(new { op = "create_box", name = "wheel", min = new V3(6, 2, 0), max = new V3(7, 3, 1) });
        Do(new { op = "create_box", name = "brick", min = new V3(0, 6, 0), max = new V3(1, 7, 1) });
        Do(new { op = "group", objects = new[] { "brick" }, name = "wall" });
    }

    private LevelDocument Document => _lab.Map.Session.Document;

    public void Dispose()
    {
        _lab.Dispose();
    }

    [Theory]
    [InlineData("hinge", 30f, 90f, 1f)]
    [InlineData("slider", 0.3f, 0.5f, 1000f)]
    public void TheSwitchesOfAJoint(string kind, float speed, float reach, float stiffness)
    {
        Do(new { op = "create_joint", kind, name = "joint", part = "arm", at = new V3(0, 2.5f, 0), axis = new V3(0, 0, 1) });
        Select("joint");
        Click("motor.", true);
        Assert.Equal(new Motor(speed), Read<Motor>("joint"));
        Click("limits.", true);
        Assert.Equal(new JointLimits(-reach, reach), Read<JointLimits>("joint"));
        Click("spring.", true);
        Assert.Equal(new JointSpring(stiffness), Read<JointSpring>("joint"));
        Click("motor.", false);
        Assert.Null(Read<Motor>("joint"));
        Click("limits.", false);
        Assert.Null(Read<JointLimits>("joint"));
        Click("spring.", false);
        Assert.Null(Read<JointSpring>("joint"));
        AllAreClicked("motor.", "limits.", "spring.");
    }

    [Fact]
    public void TheSwitchOfTwoGears()
    {
        Do(new
        {
            op = "create_joint",
            kind = "gears",
            name = "joint",
            part = "arm",
            on = "wheel",
            at = new V3(0, 2.5f, 0),
            on_at = new V3(6.5f, 2.5f, 0),
            axis = new V3(0, 0, 1),
            teeth = 10,
            on_teeth = 40
        });
        Select("joint");
        Click("inside.", true);
        Assert.True(Read<GearPair>("joint")!.Value.Inside);
        Click("inside.", false);
        Assert.False(Read<GearPair>("joint")!.Value.Inside);
        AllAreClicked("inside.");
    }

    [Fact]
    public void TheSwitchesOfWhatIsLoose()
    {
        Select("wall");
        Click("loose.", true);
        Assert.Equal(new Loose(), Read<Loose>("wall"));
        Click("apart.", true);
        Assert.Equal(new Loose(true), Read<Loose>("wall"));
        AllAreClicked("loose.", "apart.");
        Click("apart.", false);
        Assert.Equal(new Loose(), Read<Loose>("wall"));
        Click("loose.", false);
        Assert.Null(Read<Loose>("wall"));

        Select("arm");
        Click("loose.", true);
        Assert.Equal(new Loose(), Read<Loose>("arm"));
        Click("loose.", false);
        Assert.Null(Read<Loose>("arm"));
    }

    // A switch that is new has to be clicked here too.
    private void AllAreClicked(params string[] known)
    {
        var id = _lab.Map.Session.Selection.Objects.Single();
        Assert.Equal(known.Select(start => $"{start}{id}").Order(), Switches().Where(one => one.Id!.EndsWith($".{id}", StringComparison.Ordinal)).Select(one => one.Id!).Order());
    }

    private T? Read<T>(string name) where T : struct
    {
        return Document.Registry.TryGet<T>(Document.FindByName(name).Single(), out var value) ? value : null;
    }

    private void Select(string name)
    {
        _lab.Map.Session.Selection = LevelSelection.Of(Document.IdOf(Document.FindByName(name).Single()));
        _lab.Frame(2);
    }

    private IEnumerable<PanelControl> Switches()
    {
        return _lab.Panels.Read(Details).Controls.Where(control => control.Id != null && control.Kind == PanelControlKind.Checkbox);
    }

    // A person clicks it, and an agent does the same with panel-set.
    private void Click(string start, bool on)
    {
        var found = Switches().SingleOrDefault(control => control.Id!.StartsWith(start, StringComparison.Ordinal));
        Assert.True(found != null, $"There is no switch {start} in: {string.Join(", ", _lab.Panels.Read(Details).Controls.Select(control => $"{control.Id} {control.Label}"))}");
        var id = found.Id;
        var steps = _lab.Map.Session.History.Undo.Count;
        var answer = _lab.Ask("panel-set", new { panel = Details, control = id, value = on.ToString(CultureInfo.InvariantCulture).ToLowerInvariant() });
        Assert.True(answer.Status == CommandStatus.Success, answer.Message);
        _lab.Frame(2);
        Assert.Equal(steps + 1, _lab.Map.Session.History.Undo.Count);
        Assert.Equal(on, Switches().Single(control => control.Id == id).Value);
    }

    private void Do(object request)
    {
        var result = _lab.Map.Editor.ExecuteJson(_lab.Map.Session, LevelJson.Serialize(request));
        Assert.True(result.Ok, result.Error?.Message);
    }
}
