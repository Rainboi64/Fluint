//
// ArchitectureTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.Scripts;
using Fluint.Layer.Modularity;
using Fluint.Layer.Playing;
using Xunit;

namespace Fluint.Scripts.Tests;

/// <summary>The rules that keep every part of the scripts replaceable. The map editor and the levels have the same ones.</summary>
public class ArchitectureTests
{
    private static readonly string[] Modules = ["Fluint.Scripts.Engine", "Fluint.Scripts.FromFlows", "Fluint.Scripts.Boxes", "Fluint.Scripts.Commands", "Fluint.Scripts.Operations", "Fluint.Scripts.Editor", "Fluint.Scripts.Panel", "Fluint.Scripts.Shaders", "Fluint.Scripts.Materials", "Fluint.Scripts.Playing", "Fluint.Growing"];

    public static TheoryData<string> Names => new(Modules);

    private static string Source(string module, [CallerFilePath] string file = "")
    {
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", module));
    }

    private static Assembly Load(string module)
    {
        using var host = new ScriptHost();
        return AppDomain.CurrentDomain.GetAssemblies().First(assembly => assembly.GetName().Name == module);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AModuleReferencesOnlyTheLayer(string module)
    {
        var references = XDocument.Load(Path.Combine(Source(module), $"{module}.csproj")).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')));
        Assert.Equal(["Fluint.Layer"], references);
        Assert.Equal(["Fluint.Layer"], Load(module).GetReferencedAssemblies().Select(reference => reference.Name!).Where(name => name.StartsWith("Fluint.", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AModuleCanBeReplacedWhileTheProgramRuns(string module)
    {
        Assert.Equal(SwapLevel.Live, Load(module).GetCustomAttribute<ModuleSwapAttribute>()?.Level);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AModuleHasNoStaticState(string module)
    {
        foreach (var field in Load(module).GetTypes().Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute)))
                     .SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
        {
            // Constants and tables are fine; anything that can be assigned or filled later is not.
            Assert.True(field.IsLiteral || field.IsInitOnly, $"{field.DeclaringType}.{field.Name} is a static variable.");
            Assert.False(typeof(IDictionary).IsAssignableFrom(field.FieldType) || typeof(IList).IsAssignableFrom(field.FieldType) && !field.FieldType.IsArray,
                $"{field.DeclaringType}.{field.Name} is a static cache.");
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void ModulesAreTakenAsConstructorParameters(string module)
    {
        foreach (var file in Directory.GetFiles(Source(module), "*.cs", SearchOption.AllDirectories)
                     .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            Assert.DoesNotContain("GetSingleton<", File.ReadAllText(file));
        }
    }

    [Theory]
    [InlineData(typeof(IScriptBoxes), "ILevelScripts,IOldFlows,IScriptBoxes,IScriptChecker,IScriptEditor,IScriptFormat,IScriptGrowth,IScriptRunner,IScriptShaders,IScriptSurfaces")]
    [InlineData(typeof(IRunPlayer), "ICellGridFactory,ICoreScheduler,IGrowthCalculator,IPlayStages,IRunPlayer")]
    public void EveryPartIsAContractWithALifetimeAndAnImplementation(Type oneOfThem, string all)
    {
        var contracts = oneOfThem.Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.Namespace == oneOfThem.Namespace && typeof(IModule).IsAssignableFrom(type)).ToList();
        Assert.Equal(all.Split(','), contracts.Select(contract => contract.Name).Order(StringComparer.Ordinal));
        foreach (var contract in contracts)
        {
            Assert.NotNull(contract.GetCustomAttribute<InitializationAttribute>());
            Assert.Contains(Modules.SelectMany(module => Load(module).GetTypes()), type => type is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(type));
        }
    }

    [Fact]
    public void TheBuiltInBoxesHaveNoPrivileges()
    {
        // The engine has no box and names none, so that it treats all of them alike.
        Assert.DoesNotContain(Load("Fluint.Scripts.Engine").GetTypes(), type => typeof(IScriptBoxes).IsAssignableFrom(type));
        Assert.All(Load("Fluint.Scripts.Boxes").GetTypes().Where(type => typeof(IScriptBoxes).IsAssignableFrom(type)), type =>
        {
            Assert.True(type.IsPublic);

            // A box that asked for another module could do more than its caller may.
            Assert.Empty(Assert.Single(type.GetConstructors()).GetParameters());
        });
    }

    [Fact]
    public void OnlyTheCommandModuleHasCommands()
    {
        // The panel has the one that opens a script in it, as every panel has.
        Assert.Equal(["ScriptOpenCommand"], Load("Fluint.Scripts.Panel").GetTypes().Where(type => typeof(ICommand).IsAssignableFrom(type)).Select(type => type.Name));
        Assert.DoesNotContain(Modules.Where(module => module is not ("Fluint.Scripts.Commands" or "Fluint.Scripts.Panel")).SelectMany(module => Load(module).GetTypes()), type => typeof(ICommand).IsAssignableFrom(type));
    }
}
