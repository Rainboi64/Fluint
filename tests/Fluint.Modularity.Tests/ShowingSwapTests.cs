//
// ShowingSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Showings;
using Fluint.Showings;
using Xunit;
using Assert = Xunit.Assert;

namespace Fluint.Modularity.Tests;

/// <summary>What a module can show comes and goes with it, also while one of its showings is offered.</summary>
public class ShowingSwapTests
{
    private static string Source(string title)
    {
        return $$"""
                 public class TestShowings : Fluint.Layer.Showings.IShowingSource
                 {
                     public IReadOnlyList<Fluint.Layer.Showings.Showing> Showings =>
                     [
                         new("test", "{{title}}", "Like this.", [new Fluint.Layer.Showings.ShowingStep("One."), new Fluint.Layer.Showings.ShowingStep("Two.")])
                         { Stage = new Fluint.Layer.Showings.ShowingStage("[]") { Selected = ["a", "b"] } }
                     ];
                 }
                 """;
    }

    [Fact]
    public void ASourceIsReplacedWhileOneOfItsShowingsIsOffered_AndTheOldOneLeavesTheMemory()
    {
        using var lab = new Lab(services =>
        {
            services.AddInstance(new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-show-").FullName));
            services.AddModule(typeof(Player));
        });

        // Swap also checks that the old version has left the memory.
        lab.Swap(Source("Old"));
        Offer(lab);
        lab.Swap(Source("New"));
        Assert.Equal(("New", "Old"), Titles(lab));
        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Empty(lab.Swapper.CheckUnloads());
        Assert.Equal((null, "Old"), Titles(lab));
    }

    // In methods of their own, so that no hidden local variable of the test holds the module.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Offer(Lab lab)
    {
        var showings = lab.Packet.GetSingleton<IShowings>();
        showings.Offer(showings.All.Single());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string?, string?) Titles(Lab lab)
    {
        var showings = lab.Packet.GetSingleton<IShowings>();
        return (showings.All.SingleOrDefault()?.Title, showings.Now?.Showing.Title);
    }
}
