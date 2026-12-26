//
// ArchitectureTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Fluint.Layer;
using Fluint.Layer.Commands;
using Fluint.Layer.Machines;
using Fluint.Layer.Modularity;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>The rules that keep every part of the machines replaceable. The scripts and the levels have the same ones.</summary>
public class ArchitectureTests
{
    private static readonly string[] Modules = ["Fluint.Machines.Runner", "Fluint.Machines.Engine", "Fluint.Machines.Bodies", "Fluint.Machines.Air", "Fluint.Machines.Operations", "Fluint.Machines.Commands", "Fluint.Machines.Editor"];

    public static TheoryData<string> Names => new(Modules);

    private static Assembly Load(string module)
    {
        using var host = new MachineHost();
        return AppDomain.CurrentDomain.GetAssemblies().First(assembly => assembly.GetName().Name == module);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AModuleReferencesOnlyTheLayerAndCanBeReplacedWhileTheProgramRuns(string module)
    {
        var assembly = Load(module);
        Assert.Equal(["Fluint.Layer"], assembly.GetReferencedAssemblies().Select(reference => reference.Name!).Where(name => name.StartsWith("Fluint.", StringComparison.Ordinal)));
        Assert.Equal(SwapLevel.Live, assembly.GetCustomAttribute<ModuleSwapAttribute>()?.Level);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AModuleHasNoStaticState(string module)
    {
        foreach (var field in Load(module).GetTypes().Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute)))
                     .SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
        {
            Assert.True(field.IsLiteral || field.IsInitOnly, $"{field.DeclaringType}.{field.Name} is a static variable.");
            Assert.False(typeof(IDictionary).IsAssignableFrom(field.FieldType) || typeof(IList).IsAssignableFrom(field.FieldType) && !field.FieldType.IsArray,
                $"{field.DeclaringType}.{field.Name} is a static cache.");
        }
    }

    [Fact]
    public void EveryPartIsAContractWithALifetimeAndAnImplementation()
    {
        var contracts = typeof(IMachines).Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.Namespace == typeof(IMachines).Namespace && typeof(IModule).IsAssignableFrom(type)).ToList();
        Assert.Equal(["IAirflow", "IJointFinder", "ILevelHand", "ILevelKeys", "ILevelRunner", "ILooseThings", "IMachines", "IMatter", "IOutlines", "IRoundEdges"], contracts.Select(contract => contract.Name).Order(StringComparer.Ordinal));
        foreach (var contract in contracts)
        {
            Assert.NotNull(contract.GetCustomAttribute<InitializationAttribute>());
            Assert.Contains(Modules.SelectMany(module => Load(module).GetTypes()), type => type is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(type));
        }
    }

    [Fact]
    public void OnlyTheCommandModuleHasCommands()
    {
        Assert.DoesNotContain(Modules.Where(module => !module.EndsWith("Commands", StringComparison.Ordinal)).SelectMany(module => Load(module).GetTypes()), type => typeof(ICommand).IsAssignableFrom(type));
    }
}
