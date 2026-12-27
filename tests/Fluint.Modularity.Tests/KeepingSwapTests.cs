//
// KeepingSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Keeping;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>What keeps unsaved work is replaced while a level is open that is not saved.</summary>
public class KeepingSwapTests
{
    private const string Module = "Fluint.Levels.Keeping";

    [Fact]
    public void AnotherVersionKeepsTheSameCopy_AndTheOldOneLeavesTheMemory()
    {
        var workspace = new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-keep-").FullName);
        using var lab = new Lab(services =>
        {
            services.AddInstance(workspace);
            services.AddModule(typeof(Fluint.Levels.Editor.LevelDocuments));
        });
        var level = new LevelDocument();
        workspace.Documents.Add(level);

        // Load also checks that the version before has left the memory.
        lab.Load(Module);
        Name(level, "first");
        Keep(lab, level);
        var copy = Assert.Single(Copies(lab));
        lab.Load(Module, "2");
        Assert.Equal(copy, Assert.Single(Copies(lab)));
        Name(level, "second");
        Keep(lab, level);
        Assert.Equal(copy, Assert.Single(Copies(lab)));
        Assert.Contains("second", File.ReadAllText(copy));
    }

    private static string[] Copies(Lab lab)
    {
        return Directory.GetFiles(lab.Folder, "*.kept", SearchOption.AllDirectories);
    }

    private static void Name(LevelDocument level, string name)
    {
        level.Registry.Set(level.Registry.Create(), new ObjectName(name));
    }

    // In a method of its own, so that no hidden local variable of the test holds the module.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Keep(Lab lab, LevelDocument level)
    {
        var kept = lab.Packet.GetSingleton<IKeptWork>();
        Patient.Until(() => level.Revision == (lab.Packet.Resolve<LevelWorkspace>().Kept.Copies.GetValueOrDefault(level)?.State.Revision ?? -1), kept.Update);
    }
}
