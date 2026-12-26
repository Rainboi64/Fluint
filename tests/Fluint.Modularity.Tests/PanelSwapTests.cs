//
// PanelSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels;
using Xunit;
using Assert = Xunit.Assert;

namespace Fluint.Modularity.Tests;

/// <summary>A panel comes, changes and goes with its module while the program runs.</summary>
public class PanelSwapTests
{
    private static Lab CreateLab()
    {
        return new Lab(services =>
        {
            services.AddInstance(DispatchProxy.Create<ITheme, Nothing>());
            services.AddInstance(DispatchProxy.Create<ILocalizationManager, Nothing>());
            services.AddInstance(DispatchProxy.Create<ILogger, Nothing>());
            services.AddModule(typeof(PanelHost));
            services.AddModule(typeof(PanelLayout));
        });
    }

    private static string Panel(string body)
    {
        return $$"""
                 public class TestPanel : Fluint.Layer.UI.Panels.IEditorPanel
                 {
                     private int _value = 1;
                     public string Id => "test.panel";
                     public string Title => "Test";
                     public void Draw(Fluint.Layer.UI.Panels.IPanelUi ui) { {{body}} }
                 }
                 """;
    }

    [Fact]
    public void APanel_AppearsChangesAndDisappears_AndLeavesTheMemory()
    {
        using var lab = CreateLab();
        var host = lab.Packet.GetSingleton<IPanelHost>();
        Assert.Empty(host.Panels);

        // Swap also checks that the old version has left the memory.
        lab.Swap(Panel("ui.Number(\"value\", ref _value, 0, 10, \"Old\");"));
        Assert.Equal("Old", Use(host));
        lab.Swap(Panel("ui.Number(\"value\", ref _value, 0, 10, \"New\");"));
        Assert.Equal("New", Use(host));

        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Empty(host.Panels);
        Assert.Empty(lab.Swapper.CheckUnloads());
    }

    [Fact]
    public void ABrokenPanel_IsNotKeptInMemoryByItsError_AndTheNewVersionStartsWithoutIt()
    {
        using var lab = CreateLab();
        var host = lab.Packet.GetSingleton<IPanelHost>();
        lab.Swap(Panel("throw new InvalidOperationException(\"no\");"));
        Assert.Equal("InvalidOperationException: no", Problem(host));

        lab.Swap(Panel("ui.Text(\"fine\");"));

        Assert.Null(Problem(host));
    }

    private static string Copies(string title)
    {
        return $$"""
                 public class TestPanel : Fluint.Layer.UI.Panels.IEditorPanel
                 {
                     public string Id => "test.panel";
                     public string Title => "Test";
                     public bool AllowsCopies => true;
                     public System.Collections.Generic.IReadOnlyList<Fluint.Layer.UI.Panels.PanelVariant> Variants => new[]
                     {
                         new Fluint.Layer.UI.Panels.PanelVariant("a", "{{title}} A", System.Text.Json.JsonDocument.Parse("{\"shows\":\"a\"}").RootElement),
                         new Fluint.Layer.UI.Panels.PanelVariant("b", "{{title}} B", System.Text.Json.JsonDocument.Parse("{\"shows\":\"b\"}").RootElement)
                     };
                     public void Draw(Fluint.Layer.UI.Panels.IPanelUi ui) { ui.Text("{{title}} " + ui.Panel + " " + ui.State); }
                 }
                 """;
    }

    [Fact]
    public void APanelThatIsOpenTwice_IsReplaced_AndBothStayWhatTheyWere()
    {
        using var lab = CreateLab();
        var host = lab.Packet.GetSingleton<IPanelHost>();
        var layout = lab.Packet.GetSingleton<IPanelLayout>();
        lab.Swap(Copies("Old"));
        Open(layout);
        Assert.Equal(["Old test.panel {\"shows\":\"a\"}", "Old test.panel#2 {\"shows\":\"b\"}"], Texts(host));
        var before = layout.Arrangement;

        lab.Swap(Copies("New"));

        Assert.Equal(["New test.panel {\"shows\":\"a\"}", "New test.panel#2 {\"shows\":\"b\"}"], Texts(host));
        Assert.Equal("New B", TitleOf(host));
        Assert.Equal(before.Main, layout.Arrangement.Main);

        // Without the module both keep their places, for when it comes back.
        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Empty(host.Panels);
        Assert.True(layout.IsOpen("test.panel#2"));
        Assert.Empty(lab.Swapper.CheckUnloads());
    }

    private static string Wheel(string slices)
    {
        return $$"""
                 public class TestPanel : Fluint.Layer.UI.Panels.IEditorPanel
                 {
                     private int _runs;
                     public string Id => "test.panel";
                     public string Title => "Test";
                     public void Draw(Fluint.Layer.UI.Panels.IPanelUi ui) { ui.Text("ran " + _runs); }
                     public Fluint.Layer.UI.Panels.WheelOffer WheelOf(string panel) { {{slices}} }
                 }
                 """;
    }

    [Fact]
    public void WhatAPanelOffersOnTheWheel_ComesChangesAndGoesWithIt()
    {
        using var lab = CreateLab();
        var host = lab.Packet.GetSingleton<IPanelHost>();
        lab.Swap(Wheel("return new(\"Test\", [new(\"old\", \"Old\", Fluint.Layer.Input.Key.O, () => _runs++) { Place = Fluint.Layer.UI.Panels.WheelPlace.Up }]);"));
        Assert.Equal("Up Old, ran 1", RunFirst(host));
        lab.Swap(Wheel("return new(\"Test\", [new(\"new\", \"New\", Fluint.Layer.Input.Key.N, () => _runs += 5) { Place = Fluint.Layer.UI.Panels.WheelPlace.Left }]);"));
        Assert.Equal("Left New, ran 5", RunFirst(host));

        // A mistake there is only a wheel with nothing on it, and does not keep the module in the memory.
        lab.Swap(Wheel("throw new InvalidOperationException(\"no\");"));
        Assert.Equal("", RunFirst(host));
        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Equal("", RunFirst(host));
        Assert.Empty(lab.Swapper.CheckUnloads());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string RunFirst(IPanelHost host)
    {
        if (host.WheelOf("test.panel").Ring.FirstOrDefault() is not { } slice)
        {
            return "";
        }

        slice.Run!();
        return $"{slice.Place} {slice.Title}, {host.Read("test.panel").Controls.Single().Label}";
    }

    // In methods of their own, so that no hidden local variable of the test holds the panel.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Use(IPanelHost host)
    {
        return host.Set("test.panel", "value", "7").Controls.Single().Label;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? Problem(IPanelHost host)
    {
        return host.Read("test.panel").Panel.Problem;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Open(IPanelLayout layout)
    {
        layout.Open("test.panel:a", "You");
        layout.Split("test.panel", PanelSide.Right, "test.panel:b", "You");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string[] Texts(IPanelHost host)
    {
        return [.. new[] { "test.panel", "test.panel#2" }.Select(id => string.Join(" ", host.Read(id).Controls.Select(control => control.Label)))];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string TitleOf(IPanelHost host)
    {
        return host.Find("test.panel#2")!.Title;
    }

    public class Nothing : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == nameof(ILocalizationManager.Fetch) ? args![^1] : null;
        }
    }
}
