//
// LooseSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>The module with the collisions and the one with the clock are replaced while things fall. The old versions leave the memory, and their library too.</summary>
public class LooseSwapTests
{
    private const string Bodies = "Fluint.Machines.Bodies", Runner = "Fluint.Machines.Runner";

    internal static void Load(Lab lab, string module, string note)
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "swapped"), module == Bodies ? "Bepu*.dll" : "none").Append(Path.Combine(AppContext.BaseDirectory, "swapped", $"{module}.dll"))
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllBytes);
        files["note.txt"] = Encoding.UTF8.GetBytes(note);
        var report = lab.Swapper.Swap(module, lab.Store.AddVersion(module, files));
        Assert.True(report.Succeeded, report.ToString());
        Assert.True(report.Unload?.Collected != false, report.ToString());
    }

    private static LevelDocument Level()
    {
        var level = new LevelDocument();
        // A box stands on its place.
        void Add(string name, Vector3 size, Vector3 position, bool isLoose)
        {
            var entity = level.Registry.Create();
            level.Registry.Set(entity, new ObjectName(name));
            level.Registry.Set(entity, Pose.At(position));
            level.Registry.Set(entity, new SolidShape(Growth.BoxOf(new Piece(new PieceName("box"), Pose.Identity, size, "", ""))));
            if (isLoose)
            {
                level.Registry.Set(entity, new Loose());
            }
        }

        Add("ground", new(20, 1, 20), new(0, -1, 0), false);
        Add("stone", new(0.2f, 0.2f, 0.2f), new(0, 10, 0), true);
        return level;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double Height(Lab lab, LevelDocument level, double time)
    {
        lab.Packet.GetSingleton<ILevelRunner>().RunTo(level, time);
        return level.Motion.PartOf(level.FindByName("stone").Single())!.Motion.Moved(new Double3(0, 10, 0)).Y;
    }

    [Fact]
    public void AStoneGoesOnFallingWithTheNewVersion()
    {
        using var lab = new Lab();
        Load(lab, Runner, "1");
        Load(lab, Bodies, "1");
        var level = Level();
        Assert.Equal(10 - 9.81 * 0.5 / 2 * 0.5, Height(lab, level, 0.5), 0.02);
        Load(lab, Bodies, "2");
        Assert.Equal(10 - 9.81 / 2, Height(lab, level, 1), 0.03);
        Load(lab, Runner, "2");
        Assert.Equal(0, Height(lab, level, 3), 0.01);

        // Without the module everything goes back, and with it it falls again.
        lab.Packet.GetSingleton<ILevelRunner>().Stop(level);
        Load(lab, Bodies, "3");
        Assert.Equal(10 - 9.81 / 2, Height(lab, level, 1), 0.03);
    }
}
