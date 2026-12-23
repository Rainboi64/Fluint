using System;
using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

public class ResolutionTests
{
    private const string N = "Fluint.Layer.Tests.";

    // --- generics and lookup keys -------------------------------------------------------------------------

    [Fact]
    public void OpenGeneric_AnswersEveryClosedRequest()
    {
        var collection = Build.Collection();
        collection.MapTransient(typeof(IRepository<>), typeof(Repository<>));
        using var packet = collection.GenerateModulePacket(null);

        var numbers = packet.CreateTransient<IRepository<int>>();
        var words = packet.CreateTransient<IRepository<string>>();

        Assert.IsType<Repository<int>>(numbers);
        Assert.IsType<Repository<string>>(words);
        Assert.Equal(typeof(string), words.ItemType);
        Assert.True(packet.IsRegistered(typeof(IRepository<Guid>)));
    }

    [Fact]
    public void OpenGenericSingleton_IsOnePerTypeArgument()
    {
        var collection = Build.Collection();
        collection.MapSingleton(typeof(ICache<>), typeof(Cache<>));
        using var packet = collection.GenerateModulePacket(null);

        Assert.Same(packet.GetSingleton<ICache<int>>(), packet.GetSingleton<ICache<int>>());
        Assert.NotSame(packet.GetSingleton<ICache<int>>(), (object)packet.GetSingleton<ICache<string>>());
    }

    [Fact]
    public void InterfacesWithTheSameNameInDifferentNamespaces_DoNotCollide()
    {
        // The old lookup compared Type.Name ("IWidget") and returned whichever was registered first.
        var collection = Build.Collection();
        collection.MapTransient<Alpha.IWidget, Alpha.Widget>();
        collection.MapTransient<Beta.IWidget, Beta.Widget>();
        using var packet = collection.GenerateModulePacket(null);

        Assert.IsType<Alpha.Widget>(packet.CreateTransient<Alpha.IWidget>());
        Assert.IsType<Beta.Widget>(packet.CreateTransient<Beta.IWidget>());
    }

    // --- error messages -----------------------------------------------------------------------------------

    [Fact]
    public void MissingImplementation_AskedForDirectly_SaysNoModuleImplementsIt()
    {
        using var packet = Build.Collection().GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.GetSingleton<IUnplugged>());

        Assert.StartsWith($"No module implements {N}IUnplugged.", exception.Message);
        Assert.Contains("moduleManifest.json", exception.Message);
    }

    [Fact]
    public void MissingImplementation_NeededByAConstructor_NamesTheParameterAndTheChain()
    {
        var collection = Build.Collection();
        collection.MapTransient<ILamp, Lamp>();
        using var packet = collection.GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateTransient<ILamp>());

        Assert.StartsWith($"No module implements {N}IUnplugged.", exception.Message);
        Assert.Contains($"It is needed by parameter 'power' of the constructor of {N}Lamp.", exception.Message);
        Assert.Contains($"while resolving {N}ILamp ({N}Lamp)", exception.Message);
    }

    [Fact]
    public void ParameterTheLoaderCannotSupply_IsNamed()
    {
        using var packet = Build.Collection().GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateInstance<NeedsNumber>());

        Assert.Contains("cannot supply a value of type System.Int32", exception.Message);
        Assert.Contains($"parameter 'size' of the constructor of {N}NeedsNumber", exception.Message);
    }

    [Fact]
    public void ConstructorThatThrows_IsReportedWithTheClassNameAndTheOriginalError()
    {
        using var packet = Build.Collection().GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateInstance<Explodes>());

        Assert.Contains($"The constructor of {N}Explodes threw InvalidOperationException: boom", exception.Message);
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    // --- which constructor --------------------------------------------------------------------------------

    [Fact]
    public void SeveralConstructors_TheOneWithTheMostParametersIsUsed()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        Assert.Equal("(IPalette, IEventLog)", packet.CreateInstance<TwoConstructors>().Used);
    }

    [Fact]
    public void SeveralConstructors_OnesTheLoaderCannotFillAreNotConsidered()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        // The three-parameter constructor needs IUnplugged, which nothing implements.
        Assert.Equal("(IPalette)", packet.CreateInstance<OneUsableConstructor>().Used);
    }

    [Fact]
    public void SeveralConstructors_ATieIsAnErrorNotAGuess()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateInstance<TiedConstructors>());

        Assert.Contains($"{N}TiedConstructors has 2 public constructors the module loader could use", exception.Message);
        Assert.Contains($"({N}IPalette palette)", exception.Message);
        Assert.Contains($"({N}IEventLog log)", exception.Message);
    }

    [Fact]
    public void NoPublicConstructor_IsSaidPlainly()
    {
        using var packet = Build.Collection().GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateInstance<NoPublicConstructor>());

        Assert.Contains($"{N}NoPublicConstructor has no public constructor", exception.Message);
    }

    [Fact]
    public void OptionalParameterTheLoaderCannotSupply_KeepsItsDefault()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        Assert.Equal(7, packet.CreateInstance<HasOptionalNumber>().Size);
    }

    // --- registration checks ------------------------------------------------------------------------------

    [Fact]
    public void RegisteringAClassThatDoesNotImplementTheInterface_FailsAtRegistration()
    {
        var collection = Build.Collection();

        var exception = Assert.Throws<ArgumentException>(() => collection.MapTransient(typeof(IBrush), typeof(Palette)));

        Assert.Contains($"{N}Palette does not implement {N}IBrush", exception.Message);
    }

    [Fact]
    public void RegisteringAnAbstractClass_FailsAtRegistration()
    {
        var collection = Build.Collection();

        var exception = Assert.Throws<ArgumentException>(() => collection.MapSingleton(typeof(ILeft), typeof(TwoMasters)));

        Assert.Contains("not abstract", exception.Message);
    }
}
