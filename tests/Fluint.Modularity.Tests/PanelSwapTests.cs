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

    public class Nothing : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == nameof(ILocalizationManager.Fetch) ? args![^1] : null;
        }
    }
}
