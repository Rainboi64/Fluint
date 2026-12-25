//
// ArchitectureTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Fluint.Layer;
using Fluint.Layer.Measuring;
using Fluint.Layer.Modularity;
using Xunit;

namespace Fluint.Measuring.Tests;

/// <summary>The rules that keep measuring replaceable. The levels and the machines have the same ones.</summary>
public class ArchitectureTests
{
    private static readonly string[] Modules = ["Fluint.Measuring", "Fluint.Measuring.Editor"];

    public static TheoryData<string> Names => new(Modules);

    private static Assembly Load(string module)
    {
        using var host = new MeasuringHost();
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
        var contracts = typeof(IDimensions).Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.Namespace == typeof(IDimensions).Namespace && typeof(IModule).IsAssignableFrom(type)).ToList();
        Assert.Equal(["IDimensions"], contracts.Select(contract => contract.Name).Order(StringComparer.Ordinal));
        foreach (var contract in contracts)
        {
            Assert.NotNull(contract.GetCustomAttribute<InitializationAttribute>());
            Assert.Contains(Modules.SelectMany(module => Load(module).GetTypes()), type => type is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(type));
        }
    }
}
