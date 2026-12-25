//
// ArchitectureTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Modularity;
using Fluint.Layer.UI.Panels;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>The rules that keep the map editor a replaceable part. The level modules have the same ones.</summary>
public class ArchitectureTests
{
    private static readonly Assembly Module = typeof(MapController).Assembly;

    private static string Source([CallerFilePath] string file = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "Fluint.Editor.Map"));
    }

    [Fact]
    public void TheModuleReferencesOnlyTheLayer()
    {
        var references = XDocument.Load(Path.Combine(Source(), "Fluint.Editor.Map.csproj")).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')));
        Assert.Equal(["Fluint.Layer"], references);
        Assert.DoesNotContain(Module.GetReferencedAssemblies(),
            reference => reference.Name!.StartsWith("Fluint.", StringComparison.Ordinal) && reference.Name != "Fluint.Layer");
    }

    [Fact]
    public void EveryContractHasALifetimeAndAnImplementation()
    {
        var contracts = typeof(IMapTool).Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.Namespace == typeof(IMapTool).Namespace && typeof(Fluint.Layer.IModule).IsAssignableFrom(type)).ToList();
        Assert.Contains(typeof(IMapTool), contracts);
        var scripts = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "base", "Fluint.Scripts.Panel.dll")); // Only loaded as a module, so nothing here refers to it.
        foreach (var contract in contracts)
        {
            Assert.NotNull(contract.GetCustomAttribute<InitializationAttribute>());
            // The editor itself, or a module that adds something to it.
            Assert.Contains(Module.GetTypes().Concat(typeof(Fluint.Machines.Editor.JointTool).Assembly.GetTypes()).Concat(typeof(Fluint.Measuring.Editor.MeasureTool).Assembly.GetTypes()).Concat(scripts.GetTypes()),
                type => type is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(type));
        }
    }

    [Fact]
    public void TheModuleCanBeReplacedWhileTheProgramRuns()
    {
        Assert.Equal(SwapLevel.Live, Module.GetCustomAttribute<ModuleSwapAttribute>()?.Level);
    }

    [Fact]
    public void TheModuleHasNoStaticState()
    {
        foreach (var type in Module.GetTypes().Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute))))
        {
            // Constants and tables are fine; anything that can be assigned or filled later is not.
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                Assert.True(field.IsLiteral || field.IsInitOnly, $"{type}.{field.Name} is a static variable.");
                Assert.False(typeof(System.Collections.IDictionary).IsAssignableFrom(field.FieldType), $"{type}.{field.Name} is a static cache.");
            }
        }
    }

    [Fact]
    public void ModulesAreTakenAsConstructorParameters()
    {
        foreach (var file in Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories)
                     .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            Assert.DoesNotContain("GetSingleton<", File.ReadAllText(file));
        }
    }

    /// <summary>
    ///     A panel is described with <c>IPanelUi</c> only, so that it looks like all the others and agents see what is in it. When a
    ///     control is missing, it belongs in that contract, where every module gets it.
    /// </summary>
    [Fact]
    public void PanelsDoNotUseImGui()
    {
        Assert.All(Directory.GetFiles(Path.Combine(Source(), "Panels"), "*.cs"), file => Assert.DoesNotContain("ImGui", File.ReadAllText(file)));
        Assert.All(Module.GetTypes().Where(type => typeof(IEditorPanel).IsAssignableFrom(type)),
            type => Assert.Equal("Fluint.Editor.Map.Panels", type.Namespace));
    }

    /// <summary>What is not a panel yet. Take a file out of this list when it no longer needs ImGui; never add one.</summary>
    [Fact]
    public void OnlyTheseFilesStillUseImGui()
    {
        string[] known = ["Ui/ApprovalPrompt.cs", "Ui/DefaultStyle.cs", "Ui/Dialogs.cs", "Ui/MapWindow.cs", "Ui/Theme.cs"];
        var found = Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Source(), file).Replace('\\', '/'))
            .Where(file => !file.StartsWith("obj/", StringComparison.Ordinal) && !file.StartsWith("bin/", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(Path.Combine(Source(), file)).Contains("ImGuiNET", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        Assert.Equal(known, found);
    }
}
