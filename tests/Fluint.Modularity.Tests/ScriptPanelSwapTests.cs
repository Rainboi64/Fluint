//
// ScriptPanelSwapTests.cs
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
using Fluint.Layer.Scripts;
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

/// <summary>The script panel, its edit model, the engine and the boxes are replaced while a script is open. What is open, selected and in the history stays.</summary>
public class ScriptPanelSwapTests
{
    private const string Panel = "Fluint.Scripts.Panel";
    private const string Editor = "Fluint.Scripts.Editor";
    private const string Engine = "Fluint.Scripts.Engine";
    private const string Path = "scripts/a.script";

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
        foreach (var module in new[] { "Fluint.Scripts.Playing", Engine, "Fluint.Scripts.Boxes", Editor, Panel })
        {
            GrowingSwapTests.Load(lab, module);
        }

        lab.Packet.GetSingleton<IVirtualFileSystem>().Write(Path, Encoding.UTF8.GetBytes("""
            {"fluint_script":1}
            {"name":"start","box":"start","at":[0,0],"then":"own"}
            {"name":"own","box":"test-own","at":[200,0]}
            """));
        workspace.Scripts.View.Open(Path);
        return lab;
    }

    private static string Box(string input)
    {
        return $$"""
                 public sealed class Own : Fluint.Layer.Scripts.IScriptBoxes
                 {
                     [Fluint.Layer.Scripts.ScriptBox("test-own", "Mine.", Acts = true)]
                     public static void Do(double {{input}} = 1) { }
                 }
                 """;
    }

    [Fact]
    public void EveryPartIsReplacedWhileAScriptIsOpen()
    {
        var workspace = new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-script-panel-").FullName);
        using var lab = CreateLab(workspace);
        lab.Swap(Box("old"));
        Press(lab, "drawing.own");
        Set(lab, "old", "4");
        Assert.Equal("4", Setting(lab, "old"));

        // Each checks that the old version has left the memory.
        foreach (var part in new[] { Panel, Editor, Engine })
        {
            GrowingSwapTests.Load(lab, part, "2");
            Assert.Equal(["own"], workspace.Scripts.View.Drawing!.Selected);
            Assert.Contains("drawing.own", Ids(lab));
            Assert.Equal("old", Inputs(lab));
        }

        // The history is still there, and the first step is not mixed with a new one.
        Set(lab, "old", "5");
        Undo(lab);
        Assert.Equal("4", Setting(lab, "old"));
        Undo(lab);
        Assert.Null(Setting(lab, "old"));

        // The box has another input now.
        lab.Swap(Box("other"));
        Assert.Equal("other", Inputs(lab));

        // Its module is gone. The script can still be drawn, and says what is missing.
        Assert.True(lab.Swapper.Swap(Lab.Module, 0).Succeeded);
        Assert.Contains("drawing.own", Ids(lab));
        Assert.Contains("test-own", Problems(lab));
        Press(lab, "way.all");
        Press(lab, $"script.{Path}");
        Assert.Contains("drawing.start", Ids(lab));
        Assert.DoesNotContain(lab.Swapper.CheckUnloads(), unload => !unload.Collected);
    }

    [Fact]
    public void WithoutThePanelEverythingElseWorks()
    {
        var workspace = new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-script-panel-").FullName);
        using var lab = CreateLab(workspace);
        lab.Swap(Box("old"));
        Assert.Contains("drawing.start", Ids(lab));
        Assert.True(lab.Swapper.Swap(Panel, 0).Succeeded);
        Assert.DoesNotContain(lab.Packet.GetSingleton<IPanelHost>().Panels, panel => panel.Id == "script");
        Assert.Equal(1, Without(lab, "start"));
        Assert.Empty(lab.Swapper.CheckUnloads().Where(unload => !unload.Collected));
    }

    // In methods of their own, so that no hidden local variable of the test holds something of a module.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Press(Lab lab, string control)
    {
        Check(lab.Packet.GetSingleton<IPanelHost>().Press("script", control));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Set(Lab lab, string input, string value)
    {
        lab.Packet.GetSingleton<IScriptEditor>().Change(Path, [new SetScriptBox("own", PropertyMap.Empty.With(input, value))], "a");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Undo(Lab lab)
    {
        lab.Packet.GetSingleton<IScriptEditor>().Undo(Path, "a");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Without(Lab lab, string box)
    {
        return lab.Packet.GetSingleton<IScriptEditor>().Change(Path, [new RemoveScriptBox(box)], "a").Script.Boxes.Length;
    }

    /// <summary>What the box takes, as the panel is told.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Inputs(Lab lab)
    {
        return string.Join(' ', lab.Packet.GetSingleton<IScriptEditor>().Look(Path).Reading.Boxes["own"].Inputs.Select(input => input.Name));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Problems(Lab lab)
    {
        return string.Join('\n', lab.Packet.GetSingleton<IScriptEditor>().Look(Path).Problems.Select(problem => problem.Message));
    }

    private static PanelContent Check(PanelContent content)
    {
        Assert.Null(content.Panel.Problem);
        return content;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string[] Ids(Lab lab)
    {
        return [.. Check(lab.Packet.GetSingleton<IPanelHost>().Read("script")).Controls.Select(control => control.Id ?? "")];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? Setting(Lab lab, string name)
    {
        return lab.Packet.GetSingleton<IScriptEditor>().Look(Path).Script.Boxes.Single(box => box.Name == "own").Set[name];
    }

    public class English : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method!.Name == "Fetch" ? args![^1] : null;
        }
    }
}
