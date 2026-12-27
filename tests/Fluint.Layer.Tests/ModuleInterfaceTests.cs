using System.Linq;
using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

/// <summary>Which interface a class is registered under, and with which lifetime.</summary>
public class ModuleInterfaceTests
{
    private const string N = "Fluint.Layer.Tests.";

    [Fact]
    public void TheMostSpecificInterfaceWins_WhenInterfacesInheritFromEachOther()
    {
        // Circle : ICircle, and ICircle : IShape. Both carry [Initialization]; ICircle is the one meant.
        Assert.True(ModulesManager.TryGetParentModule(typeof(Circle), out var parent));
        Assert.Equal(typeof(ICircle), parent);
        Assert.Equal(InitializationMethod.Singleton, ModulesManager.GetLifetime(parent));
    }

    [Fact]
    public void TheInterfaceWithTheAttributeWins_OverAnUnrelatedOneWithout()
    {
        Assert.True(ModulesManager.TryGetParentModule(typeof(TaggedAndUntagged), out var parent));
        Assert.Equal(typeof(ITagged), parent);
    }

    [Fact]
    public void TwoUnrelatedInterfacesWithTheAttribute_IsAnErrorThatNamesBoth()
    {
        var exception = Assert.Throws<ModuleException>(
            () => ModulesManager.TryGetParentModule(typeof(TwoMasters), out _));

        Assert.Contains($"{N}TwoMasters implements 2 unrelated module interfaces", exception.Message);
        Assert.Contains("each have an [Initialization] attribute", exception.Message);
        Assert.Contains($"{N}ILeft, {N}IRight", exception.Message);
    }

    [Fact]
    public void TwoUnrelatedInterfacesWithoutTheAttribute_IsAlsoAnError()
    {
        var exception = Assert.Throws<ModuleException>(
            () => ModulesManager.TryGetParentModule(typeof(TwoUntaggedMasters), out _));

        Assert.Contains("none of them has an [Initialization] attribute", exception.Message);
        Assert.Contains($"{N}IAlsoUntagged, {N}IUntagged", exception.Message);
    }

    [Fact]
    public void TwoInstancedInterfaces_AreFine_BecauseInstancedModulesAreFoundByType()
    {
        Assert.True(ModulesManager.TryGetParentModule(typeof(BetaPlugin), out var parent));
        Assert.Equal(typeof(ICommand), parent);

        var collection = Build.Collection();
        Assert.True(collection.AddModule(typeof(BetaPlugin)));
        using var packet = collection.GenerateModulePacket(null);

        // Created once, and visible through both interfaces.
        Assert.Same(packet.GetInstances<IPlugin>().Single(), packet.GetInstances<ICommand>().Single());
    }

    [Fact]
    public void OpenGenericClass_IsKeyedOnTheOpenInterface()
    {
        Assert.True(ModulesManager.TryGetParentModule(typeof(Repository<>), out var parent));
        Assert.Equal(typeof(IRepository<>), parent);
    }

    [Fact]
    public void AClassWithNoModuleInterface_IsNotAModule()
    {
        Assert.False(ModulesManager.TryGetParentModule(typeof(TwoConstructors), out _));
        Assert.False(new ModuleCollection().AddModule(typeof(TwoConstructors)));
    }

    [Fact]
    public void AClassThatSaysSo_IsNotAModule_AlthoughItImplementsAModuleInterface()
    {
        Assert.False(ModulesManager.TryGetParentModule(typeof(UntaggedInFront), out _));
        Assert.False(new ModuleCollection().AddModule(typeof(UntaggedInFront)));

        // Whoever derives from it is asked again.
        Assert.True(ModulesManager.TryGetParentModule(typeof(UntaggedBehind), out _));
    }

    [NotAModule]
    private class UntaggedInFront : IUntagged;

    private sealed class UntaggedBehind : UntaggedInFront;

    [Fact]
    public void AddModule_ReadsTheLifetimeFromAnAttributeDeclaredOutsideFluintLayer()
    {
        var collection = Build.Collection();
        collection.AddModule(typeof(Palette)); // [Initialization(Singleton)]
        collection.AddModule(typeof(Brush)); // [Initialization(Transient)]
        collection.AddModule(typeof(Pencil)); // [Initialization(Scoped)], the old name
        collection.AddModule(typeof(Repository<>)); // open generic, transient
        collection.AddModule(typeof(AlphaPlugin)); // [Initialization(Instanced)]
        collection.AddModule(typeof(OnlyUntagged)); // no attribute: transient by default
        using var packet = collection.GenerateModulePacket(null);

        Assert.Same(packet.GetSingleton<IPalette>(), packet.GetSingleton<IPalette>());
        Assert.NotSame(packet.CreateTransient<IBrush>(), packet.CreateTransient<IBrush>());
        Assert.NotSame(packet.CreateTransient<IPencil>(), packet.CreateTransient<IPencil>());
        Assert.IsType<Repository<int>>(packet.CreateTransient<IRepository<int>>());
        Assert.IsType<AlphaPlugin>(packet.GetInstances().Single());
        Assert.NotSame(packet.CreateTransient<IUntagged>(), packet.CreateTransient<IUntagged>());
    }
}
