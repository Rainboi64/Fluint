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
        foreach (var contract in contracts)
        {
            Assert.NotNull(contract.GetCustomAttribute<InitializationAttribute>());
            Assert.Contains(Module.GetTypes(), type => type is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(type));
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
}
