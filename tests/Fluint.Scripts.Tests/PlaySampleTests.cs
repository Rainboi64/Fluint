//
// PlaySampleTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>The levels in samples/scripts do what the articles say. They are made only of scripts and prefabs.</summary>
public sealed class PlaySampleTests : IDisposable
{
    private readonly ScriptHost _host = new();

    private LevelMotion Motion => _host.Level.Motion;

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Load(string level, params string[] scripts)
    {
        foreach (var name in scripts)
        {
            _host.Write($"scripts/{name}.script", ScriptHost.Sample(name));
        }

        _host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{level}.json")));
        Assert.All(_host.Packet.GetSingleton<ILevelScripts>().Inspect(_host.Level).Actors, actor => Assert.Empty(actor.Problems));
    }

    private void To(double seconds)
    {
        _host.Packet.GetSingleton<ILevelRunner>().RunTo(_host.Level, seconds);
    }

    // How far a leaf is from the middle of its door.
    private float Open(string door)
    {
        var copy = _host.Level.PoseOf(Assert.Single(_host.Level.FindByName(door)));
        // Until its leaf moves for the first time, the copy is drawn as one.
        return Motion.Things.SingleOrDefault(thing => thing.Name == $"{door}/leaf") is { } leaf ? MathF.Abs(leaf.Pose.Position.X - copy.Position.X) : 0;
    }

    [Fact]
    public void ThreeDoors_OpenByThemselves_EachWithItsOwnSpeed()
    {
        Load("doors", "door", "walk");
        To(0.1);
        Assert.Equal(0, Open("door-quick"), 3);
        var (quick, calm, slow) = (new List<float>(), new List<float>(), new List<float>());
        for (var time = 0.1; time < 12; time += 0.1)
        {
            To(time);
            quick.Add(Open("door-quick"));
            calm.Add(Open("door-calm"));
            slow.Add(Open("door-slow"));
        }

        // In a tenth of a second.
        Assert.Equal(0.4, Fastest(quick), 0.11);
        Assert.Equal(0.1, Fastest(calm), 0.03);
        Assert.Equal(0.04, Fastest(slow), 0.02);
        // Ada walks to and fro in 6 seconds, so the first door is shut in between.
        Assert.True(quick.Skip(30).Any(open => open < 0.001f) && quick.Max() > 0.99f);

        static double Fastest(List<float> places)
        {
            return places.Zip(places.Skip(1), (one, next) => Math.Abs(next - one)).Max();
        }
    }

    [Fact]
    public void ALeverSwitchesOnlyItsOwnLamps()
    {
        Load("lamps", "lamp", "lever", "walk");
        To(0.2);
        Assert.Equal([], Lit());
        To(1.9);
        Assert.Equal(["lamp-a", "lamp-b"], Lit());
        To(3.4);
        Assert.Equal(["lamp-a", "lamp-b", "lamp-c"], Lit());
        // Ada comes for the second time.
        To(5.9);
        Assert.Equal(["lamp-c"], Lit());

        IEnumerable<string> Lit()
        {
            return Motion.Things.Where(thing => thing.Pieces.Any(piece => piece.Role?.ClassName == "light")).Select(thing => thing.Name.Split('/')[0]).Order(StringComparer.Ordinal);
        }
    }
}
