//
// WorldTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>The project samples/world: rain, people and asteroids that know nothing of each other, only the values of the ground.</summary>
public sealed class WorldTests : IDisposable
{
    private readonly ScriptHost _host = new();
    private readonly LevelDocument _level;

    public WorldTests()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "samples", "world");
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            _host.Project.Write(Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllBytes(file));
        }

        _level = _host.Packet.GetSingleton<ILevelDocuments>().Open("levels/world.level");
        _host.Workspace.Documents.Add(_level);
        _host.Workspace.Current = _level;
    }

    private ILevelRunner Clock => _host.Packet.GetSingleton<ILevelRunner>();

    private ILevelScripts Scripts => _host.Packet.GetSingleton<ILevelScripts>();

    public void Dispose()
    {
        _host.Dispose();
    }

    private float[] Cells(string value)
    {
        return (float[])_level.Values.FieldOf(value)!.Cells;
    }

    private int Count(string script)
    {
        return Scripts.Inspect(_level).Actors.Count(actor => actor.Script == $"scripts/{script}.script");
    }

    // As a person who holds a brush over the west of the land.
    private void Hold(string script, double from, double to)
    {
        for (var time = from; time < to; time += 0.25)
        {
            Clock.RunTo(_level, time);
            Scripts.Hold(_level, $"scripts/{script}.script", PropertyMap.Empty, new ScriptSignal(ScriptSignal.Held) { Place = Pose.At(new Vector3(-20, 8, 10)), Size = 1, Number = 1 });
        }
    }

    [Fact]
    public void ItRains_PeopleSettleNearTheWater_AndAsteroidsLeaveHoles()
    {
        var before = (float[])Cells("Height").Clone();
        Assert.True(before.Max() - before.Min() > 5);
        Assert.All(Scripts.Inspect(_level).Actors, actor => Assert.Empty(actor.Problems));

        Hold("clouds", 0.25, 4);
        Assert.True(Cells("Water").Max() > 0);
        var carved = (float[])Cells("Height").Clone();
        Assert.True(carved.Zip(before, (now, then) => then - now).Max() > 0.1);

        Clock.RunTo(_level, 20);
        Assert.InRange(Count("house"), 3, 1000);
        Assert.True(Cells("Road").Max() > 0.5);

        Assert.Equal(0, Cells("Burnt").Max());
        Hold("asteroids", 20.25, 22);
        Clock.RunTo(_level, 26);
        Assert.True(Cells("Burnt").Max() > 0.5);
        Assert.Equal(0, Count("asteroid")); // All of them have come down.
        Assert.Null(_level.Motion.Message);
        Assert.All(Scripts.Inspect(_level).Actors, actor => Assert.Empty(actor.Problems));

        // Nothing of it is in the level.
        Clock.Stop(_level);
        Assert.Equal(before, Cells("Height"));
        Assert.Equal(0, Count("house"));
    }

    [Fact]
    public void AnAsteroidBreaksTheHousesNearIt_AndTheirPiecesFlyAndComeToRest()
    {
        Clock.RunTo(_level, 12);
        var houses = Houses();
        Assert.InRange(houses.Count, 3, 1000);
        Assert.Equal(0, _level.Motion.LooseThings);

        // Beside the first one, so that the hole does not take it.
        var first = houses[0];
        Fall(first.Place + new Vector3(11, 0, 0));
        Clock.RunTo(_level, 14.5);
        Assert.Null(_level.Motion.Message);
        var pieces = Pieces(first.Name);
        Assert.Equal(5, pieces.Count);
        Assert.All(pieces, piece => Assert.True(piece.IsLoose));
        Assert.True(pieces.Max(piece => (piece.Pose.Position - first.Place).Length()) > 3);
        Assert.Equal(5, pieces.Select(piece => piece.FallsWith).Distinct().Count());
        Assert.Contains(_level.Motion.Things, thing => thing.Name.StartsWith("a stone", StringComparison.Ordinal) && thing.IsLoose);

        // One far away stands as it stood.
        var far = houses.MaxBy(house => (house.Place - first.Place).Length());
        Assert.True((far.Place - first.Place).Length() > 23, "All of them were near.");
        Assert.DoesNotContain(Pieces(far.Name), piece => piece.IsLoose);

        // They lie on the ground, and people go on building.
        Clock.RunTo(_level, 40);
        Assert.Null(_level.Motion.Message);
        var ground = _level.Values.SurfaceOf(_level.FindByName("land")[0])!;
        Assert.All(Pieces(first.Name), piece =>
        {
            Assert.True(piece.Speed.Length() < 0.3f, $"{piece.Name} still moves with {piece.Speed.Length()} m/s.");
            Assert.InRange(piece.Pose.Position.Y - ground.Under(piece.Pose.Position)!.Value.Position.Y, -0.3, 2);
        });
        Assert.True(Houses().Count > houses.Count);
        Assert.All(Scripts.Inspect(_level).Actors, actor => Assert.Empty(actor.Problems));

        List<(string Name, Vector3 Place)> Houses()
        {
            return [.. _level.Motion.Things.Where(thing => thing.Name.EndsWith("/walls", StringComparison.Ordinal)).Select(thing => (thing.Name[..^"/walls".Length], thing.Pose.Position))];
        }

        List<StageThing> Pieces(string house)
        {
            return [.. _level.Motion.Things.Where(thing => thing.Name.StartsWith($"{house}/", StringComparison.Ordinal))];
        }

        void Fall(Vector3 place)
        {
            Scripts.Hold(_level, "scripts/asteroids.script", PropertyMap.Empty, new ScriptSignal(ScriptSignal.Held) { Place = Pose.At(place), Size = 1, Number = 1 });
        }
    }
}
