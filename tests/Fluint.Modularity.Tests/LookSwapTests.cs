//
// LookSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels.Looks;
using Xunit;

namespace Fluint.Modularity.Tests;

/// <summary>A look for the views comes, changes and goes with its module while the program runs.</summary>
public class LookSwapTests
{
    private static string Look(string title)
    {
        return $$"""
                 [Fluint.Layer.Levels.Looks.ViewLook("mine", "{{title}}", 5)]
                 public class TestLook : Fluint.Layer.Levels.Looks.IViewLook
                 {
                     public void Draw(Fluint.Layer.Levels.Looks.IViewFrame frame)
                     {
                         frame.DrawFaces(new Fluint.Layer.Levels.Looks.FacePass { Name = "faces", Shader = "out_color = vec4(1.0);" });
                     }
                 }
                 """;
    }

    [Fact]
    public void ALook_AppearsChangesAndDisappears_AndLeavesTheMemory()
    {
        using var lab = new Lab();
        // The view that the map editor asks on every frame.
        var looks = lab.Packet.ViewInstances<IReadOnlyList<ViewLookEntry>>(ViewLooks.Among);
        Assert.Empty(Titles(looks));

        // Swap also checks that the old version has left the memory.
        lab.Swap(Look("Old"));
        Assert.Equal(["Old"], Titles(looks));
        lab.Swap(Look("New"));
        Assert.Equal(["New"], Titles(looks));

        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Empty(Titles(looks));
        Assert.Empty(lab.Swapper.CheckUnloads());
    }

    // In a method of its own, so that no hidden local variable of the test holds a look.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string[] Titles(InstancedView<IReadOnlyList<ViewLookEntry>> looks)
    {
        return [.. looks.Value.Select(look => look.About.Title)];
    }
}
