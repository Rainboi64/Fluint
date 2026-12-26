//
// AirSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>The module that says how air pushes is replaced while something light falls through it. The old version leaves the memory.</summary>
public class AirSwapTests
{
    private const string Air = "Fluint.Machines.Air";

    private static LevelDocument Level(bool isOnRail)
    {
        var level = new LevelDocument();
        level.Registry.Set(level.Registry.Create(), Layer.Machines.Air.Usual with { Density = 60 });
        var entity = level.Registry.Create();
        level.Registry.Set(entity, new ObjectName("box"));
        level.Registry.Set(entity, Pose.At(new(0, 1000, 0)));
        level.Registry.Set(entity, new SolidShape(Growth.BoxOf(new Piece(new PieceName("box"), Pose.Identity, Vector3.One, "", ""))));
        level.Registry.Set(entity, new Loose());
        if (isOnRail)
        {
            // It slides straight down, so it falls like a free one, but the engine for joints moves it.
            var rail = level.Registry.Create();
            level.Registry.Set(rail, new ObjectName("rail"));
            level.Registry.Set(rail, Pose.At(new(0, 1000, 0)));
            level.Registry.Set(rail, new Joint(JointKind.Slider, level.IdOf(entity), StableId.None));
        }

        return level;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double Speed(Lab lab, LevelDocument level, double time)
    {
        // By where it is: a part on a joint does not say how fast it is.
        const double shortly = 0.1;
        return (Height(time - shortly) - Height(time)) / shortly;

        double Height(double at)
        {
            lab.Packet.GetSingleton<ILevelRunner>().RunTo(level, at);
            return level.Motion.PartOf(level.FindByName("box").Single())!.Motion.Moved(new Double3(0, 1000, 0)).Y;
        }
    }

    [Theory]
    [InlineData("Fluint.Machines.Bodies", false)]
    [InlineData("Fluint.Machines.Engine", true)]
    public void ABoxGoesOnFallingThroughAirWithTheNewVersion(string mover, bool isOnRail)
    {
        using var lab = new Lab();
        LooseSwapTests.Load(lab, "Fluint.Machines.Runner", "1");
        LooseSwapTests.Load(lab, Air, "1");
        LooseSwapTests.Load(lab, mover, "1");
        var level = Level(isOnRail);
        // 1000 kg/m³ in air of 60 kg/m³ falls with sqrt(2 m g / (density * 1.05 * area)) in the end.
        var most = Math.Sqrt(2 * 1000 * 9.81 / (60 * 1.05));
        Assert.Equal(most, Speed(lab, level, 15), 0.6);
        LooseSwapTests.Load(lab, Air, "2");
        Assert.Equal(most, Speed(lab, level, 16), 0.6);
        // The new version is really asked: thicker air slows it down.
        level.Registry.Set(level.AirEntry()!.Value, level.Air!.Value with { Density = 100 });
        Assert.Equal(Math.Sqrt(2 * 1000 * 9.81 / (100 * 1.05)), Speed(lab, level, 22), 0.6);
    }
}
