//
// FlowPanelSwapTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Levels.Editor;
using Fluint.Levels.Queries;
using Fluint.UI.Base.Panels;
using Fluint.VirtualFileSystem.Base;
using Xunit;
using Assert = Xunit.Assert;

namespace Fluint.Modularity.Tests;

/// <summary>The flow panel, its edit model, the engine and the boxes are replaced while a flow is open. What is open, selected and in the history stays.</summary>
public class FlowPanelSwapTests
{
    private const string Panel = "Fluint.Flows.Panel";
    private const string Editor = "Fluint.Flows.Editor";
    private const string Engine = "Fluint.Scripts.Playing";
    private const string Path = "flows/a.flow";

    private static Lab CreateLab(LevelWorkspace workspace)
    {
        var lab = new Lab(services =>
        {
            services.AddInstance(workspace);
            services.AddModule(typeof(FolderFileSystem));
            services.AddModule(typeof(LevelEditor));
            services.AddModule(typeof(LevelQueries));
            services.AddModule(typeof(SolidTriangulator));
            services.AddInstance(DispatchProxy.Create<ITheme, PanelSwapTests.Nothing>());
            services.AddInstance(DispatchProxy.Create<ILocalizationManager, English>());
            services.AddInstance(DispatchProxy.Create<ILogger, PanelSwapTests.Nothing>());
            services.AddModule(typeof(PanelHost));
        });
        foreach (var module in new[] { Engine, "Fluint.Flows.Boxes", Editor, Panel })
        {
            FlowSwapTests.Load(lab, module);
        }

        lab.Packet.GetSingleton<IVirtualFileSystem>().Write(Path, Encoding.UTF8.GetBytes("""
            {"fluint_flow":1}
            {"name":"clock","box":"clock","at":[0,0],"to":{"out":["own.in"]}}
            {"name":"own","box":"test-own","at":[200,0]}
            """));
        workspace.Flows.View.Trail.Add(new FlowPlace(Path));
        return lab;
    }

    private static string Box(string settings)
    {
        return $$"""
                 [Fluint.Layer.Playing.FlowNode("test-own", "Mine.")]
                 [Fluint.Layer.Playing.In<Fluint.Layer.Playing.Thing>("in")]
                 public sealed class Own : Fluint.Layer.Playing.FlowNode<Own.Options>
                 {
                     protected override void Run(Fluint.Layer.Playing.IFlow flow, Options settings) { }
                     public sealed class Options { {{settings}} }
                 }
                 """;
    }

    [Fact]
    public void EveryPartIsReplacedWhileAFlowIsOpen()
    {
        var workspace = new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-flow-panel-").FullName);
        using var lab = CreateLab(workspace);
        lab.Swap(Box("[Fluint.Layer.Values.Value(\"Of the old one.\")] public double Old { get; init; } = 1;"));
        Press(lab, "box.own");
        Set(lab, "set.old", "4");
        Assert.Equal("4", Setting(lab, "old"));

        Press(lab, "menu.copy");

        // Each checks that the old version has left the memory.
        FlowSwapTests.Load(lab, Panel, "2");
        Assert.Equal(["own"], workspace.Flows.View.Selected);
        Assert.Contains("set.old", Ids(lab));
        FlowSwapTests.Load(lab, Editor, "2");
        Assert.Contains("set.old", Ids(lab));
        FlowSwapTests.Load(lab, Engine, "2");
        Assert.Contains("set.old", Ids(lab));

        // The history is still there, and the first step is not mixed with a new one.
        Set(lab, "set.old", "5");
        Press(lab, "undo");
        Assert.Equal("4", Setting(lab, "old"));
        Press(lab, "undo");
        Assert.Null(Setting(lab, "old"));

        // The box has other settings now.
        lab.Swap(Box("[Fluint.Layer.Values.Value(\"Of the new one.\")] public double New { get; init; } = 1;"));
        Assert.Contains("set.new", Ids(lab));
        Assert.DoesNotContain("set.old", Ids(lab));

        // Its module is gone. The flow can still be drawn, and says what is missing.
        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Contains("test-own", Texts(lab));
        Press(lab, "way.all");
        Press(lab, $"flow.{Path}");
        Press(lab, "box.clock");
        Press(lab, "box.delete");
        Assert.Equal("own", Assert.Single(lab.Packet.GetSingleton<IFlowEditor>().Look(Path).Flow.Boxes).Name);
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);
    }

    [Fact]
    public void WithoutThePanelEverythingElseWorks()
    {
        var workspace = new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-flow-panel-").FullName);
        using var lab = CreateLab(workspace);
        lab.Swap(Box(""));
        Assert.Contains("box.clock", Ids(lab));
        Assert.True(lab.Swapper.Swap(Panel, 0).Succeeded);
        Assert.DoesNotContain(lab.Packet.GetSingleton<IPanelHost>().Panels, panel => panel.Id == "flow");
        var editor = lab.Packet.GetSingleton<IFlowEditor>();
        Assert.Equal(1, editor.Change(Path, [new RemoveFlowBox("clock")], "a").Flow.Boxes.Length);
        Assert.Empty(lab.Swapper.CheckUnloads().Where(unload => !unload.Collected));
    }

    // In methods of their own, so that no hidden local variable of the test holds something of a module.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Press(Lab lab, string control)
    {
        Check(lab.Packet.GetSingleton<IPanelHost>().Press("flow", control));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Set(Lab lab, string control, string value)
    {
        Check(lab.Packet.GetSingleton<IPanelHost>().Set("flow", control, value));
    }

    private static PanelContent Check(PanelContent content)
    {
        Assert.Null(content.Panel.Problem);
        return content;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string[] Ids(Lab lab)
    {
        return [.. Check(lab.Packet.GetSingleton<IPanelHost>().Read("flow")).Controls.Select(control => control.Id ?? "")];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Texts(Lab lab)
    {
        return string.Join('\n', Check(lab.Packet.GetSingleton<IPanelHost>().Read("flow")).Controls.Select(control => control.Label));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? Setting(Lab lab, string name)
    {
        return lab.Packet.GetSingleton<IFlowEditor>().Look(Path).Flow.Find("own")!.Settings[name];
    }

    public class English : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == "Fetch" ? args![^1] : null;
        }
    }
}
