//
// AirViewTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO;
using System.Reflection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Arrows, colours and smoke in the views, each by itself.</summary>
public sealed class AirViewTests : IDisposable
{
    private readonly MapDriver _map;
    private readonly Counted _loose;
    private readonly ILevelRunner _runner;

    // A crate of a metre that falls.
    public AirViewTests()
    {
        var host = new Levels.Tests.TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        _map = new MapDriver(host);
        var loose = Counted.Of(host.Packet.GetSingleton<ILooseThings>());
        _loose = (Counted)(object)loose;
        _runner = host.Packet.GetSingleton<ILevelRunner>();
        IReadOnlyList<IMapOverlay> overlays = [new AirOverlay(host.Packet.GetSingleton<IMachines>(), loose)];
        _map.Map.Overlays = () => overlays;
        _map.Box("crate", new(-0.5f, 9, -0.5f), new(0.5f, 10, 0.5f));
        Do(new { op = "set_loose", objects = new[] { "crate" } });
        Do(new { op = "set_air" });
        _map.Session.Selection = LevelSelection.Empty;
        _map.Session.Cameras["2"] = new LevelCamera(new Vector3(6, 6, 8), new Vector3(0, 5, 0), 60) { View = LevelView.Perspective };
    }

    public void Dispose()
    {
        _map.Dispose();
    }

    [Fact]
    public void WhatIsOffIsNotAskedForAndNotDrawn()
    {
        _runner.RunTo(_map.Document, 1);
        var without = Drawn(AirMarks.None);
        Assert.Equal(0, _loose.Asked);

        // An arrow is a line with a point. Colours are areas. Smoke has only lines, and many.
        var arrows = Drawn(AirMarks.Arrows);
        Assert.InRange(arrows.Lines, without.Lines + 1, without.Lines + 60);
        Assert.Equal(arrows.Lines - without.Lines, arrows.Triangles - without.Triangles);
        var colours = Drawn(AirMarks.Colours);
        Assert.Equal(without.Lines, colours.Lines);
        Assert.True(colours.Triangles > without.Triangles);
        var smoke = Drawn(AirMarks.Smoke);
        Assert.Equal(without.Triangles, smoke.Triangles);
        Assert.True(smoke.Lines > without.Lines + 500, $"{smoke.Lines}");
        var all = Drawn(AirMarks.Arrows | AirMarks.Colours | AirMarks.Smoke);
        Assert.Equal((arrows.Lines + smoke.Lines - without.Lines, arrows.Triangles + colours.Triangles - without.Triangles), all);

        var asked = _loose.Asked;
        Assert.Equal(without, Drawn(AirMarks.None));
        Assert.Equal(asked, _loose.Asked);
    }

    [Fact]
    public void ItIsAskedForOnceForEachStep_AndGoneWhenTheLevelStops()
    {
        var before = Drawn(AirMarks.Arrows);
        _runner.RunTo(_map.Document, 1);
        Assert.True(Drawn(AirMarks.Arrows).Lines > before.Lines);
        var asked = _loose.Asked;
        _map.Frame();
        _map.Frame();
        Assert.Equal(asked, _loose.Asked);
        _runner.RunTo(_map.Document, 1.5);
        _map.Frame();
        Assert.Equal(asked + 1, _loose.Asked);
        _runner.Stop(_map.Document);
        Assert.Equal(before, Drawn(AirMarks.Arrows));

        // Without air there is nothing, whatever runs.
        Do(new { op = "set_air", air = false });
        _runner.RunTo(_map.Document, 1);
        Assert.Equal(Drawn(AirMarks.None).Lines, Drawn(AirMarks.Arrows | AirMarks.Smoke).Lines);
    }

    private (int Lines, int Triangles) Drawn(AirMarks marks)
    {
        _map.Map.State.Air = marks;
        _map.Frame();
        var paper = new OthersTests.Paper(_map.Map.ViewOf(_map.Of(LevelView.Perspective))!);
        _map.Map.Draw(paper);
        return (paper.Lines, paper.Triangles);
    }

    private void Do(object request)
    {
        var result = _map.Host.Editor.ExecuteJson(_map.Session, LevelJson.Serialize(request));
        Assert.True(result.Ok, result.Error?.Message);
    }

    // Everything goes on to the real one.
    public class Counted : DispatchProxy
    {
        private ILooseThings? _things;

        public int Asked { get; private set; }

        public static ILooseThings Of(ILooseThings things)
        {
            var counted = Create<ILooseThings, Counted>();
            ((Counted)(object)counted)._things = things;
            return counted;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
        {
            Asked += method!.Name == nameof(ILooseThings.AirOn) ? 1 : 0;
            return method.Invoke(_things, arguments);
        }
    }
}
