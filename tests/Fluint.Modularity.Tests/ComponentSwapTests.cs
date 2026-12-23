//
// ComponentSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Modularity.Tests;

public class ComponentSwapTests
{
    // Modules give and read their component through this interface, because the test cannot name the struct.
    private static string Health(string fields, string set, string show, string name)
    {
        return $$"""
                 [Component("{{name}}")]
                 public struct Health { {{fields}} }
                 public class Tool : ITool
                 {
                     private readonly Registry _registry;
                     public Tool(Registry registry) { _registry = registry; }
                     public string Name
                     {
                         get
                         {
                             var text = "";
                             foreach (var row in _registry.View<Health>()) { ref var value = ref row.Item1; text += {{show}} + ";"; }
                             if (text == "") { var entity = _registry.Create(); _registry.Add(entity, new Health { {{set}} }); }
                             return text;
                         }
                     }
                 }
                 """;
    }

    private static ITool Tool(Lab lab)
    {
        return lab.Packet.GetInstances().OfType<ITool>().Single();
    }

    [Fact]
    public void ComponentValues_MoveToTheNewStruct_ByNameAndField()
    {
        var registry = new Registry();
        using var lab = new Lab(services => services.AddInstance(registry));
        lab.Swap(Health("public int Points; public string Label;", "Points = 7, Label = \"x\"", "value.Points + value.Label", "test.fields"));
        _ = Tool(lab).Name;
        Assert.Equal("7x;", Tool(lab).Name);

        // The new version has another field and a wider type.
        var report = lab.Swap(Health("public string Label; public long Points; public int Armor;", "Points = 1",
            "value.Points + value.Label + value.Armor", "test.fields"));

        Assert.Equal(1, report.MigratedComponents);
        Assert.Equal("7x0;", Tool(lab).Name);
    }

    [Fact]
    public void AVersionWithoutTheComponent_IsRefused_WhileEntitiesHaveIt()
    {
        var registry = new Registry();
        using var lab = new Lab(services => services.AddInstance(registry));
        lab.Swap(Health("public int Points;", "Points = 7", "value.Points", "test.health"));
        _ = Tool(lab).Name;

        var report = lab.Swapper.Swap(Lab.Module,
            lab.Add(Health("public int Points;", "Points = 7", "value.Points", "test.other")));

        Assert.False(report.Succeeded);
        Assert.Contains("test.health", report.Error);
        Assert.Equal("7;", Tool(lab).Name);
        Assert.All(lab.Swapper.CheckUnloads(), unload => Assert.True(unload.Collected));
    }

    [Fact]
    public void ManySwaps_ReuseTheComponentTypeNumbers()
    {
        var registry = new Registry();
        using var lab = new Lab(services => services.AddInstance(registry));
        var one = lab.Add(Health("public int Points;", "Points = 7", "value.Points", "test.many"));
        var two = lab.Add(Health("public int Points; public int More;", "Points = 7", "value.Points", "test.many"));

        for (var i = 0; i < 40; i++)
        {
            var report = lab.Swapper.Swap(Lab.Module, i % 2 == 0 ? one : two);
            Assert.True(report.Succeeded, report.ToString());
            Assert.True(report.Unload?.Collected != false, report.ToString());
            _ = Tool(lab).Name;
        }

        Assert.Equal("7;", Tool(lab).Name);
    }
}
