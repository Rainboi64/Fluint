using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

public class LifetimeTests
{
    [Fact]
    public void Transient_GivesANewObjectEveryTime()
    {
        var collection = Build.Collection();
        collection.MapTransient<IBrush, Brush>();
        using var packet = collection.GenerateModulePacket(null);

        var first = packet.CreateTransient<IBrush>();
        var second = packet.CreateTransient<IBrush>();

        Assert.NotSame(first, second);
        Assert.Equal(2, packet.GetSingleton<IEventLog>().Count("ctor:Brush"));
    }

    [Fact]
    public void Singleton_GivesTheSameObjectEveryTime()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        var first = packet.GetSingleton<IPalette>();
        var second = packet.GetSingleton<IPalette>();
        var third = packet.Resolve<IPalette>();

        Assert.Same(first, second);
        Assert.Same(first, third);
        Assert.Equal(1, packet.GetSingleton<IEventLog>().Count("ctor:Palette"));
    }

    [Fact]
    public void Singleton_IsOnePerPacket_NotOnePerProcess()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var one = collection.GenerateModulePacket(null);
        using var two = collection.GenerateModulePacket(null);

        Assert.NotSame(one.GetSingleton<IPalette>(), two.GetSingleton<IPalette>());
    }

    [Fact]
    public void Scoped_IsOnlyAnotherNameForTransient()
    {
        Assert.Equal(InitializationMethod.Transient, InitializationMethod.Scoped);
        Assert.Equal(0, (int)InitializationMethod.Scoped);

        var collection = Build.Collection();
        collection.MapScoped<IBrush, Brush>();
        using var packet = collection.GenerateModulePacket(null);

        // The old method name still works, and still returns a new object per call.
        Assert.NotSame(packet.CreateScoped<IBrush>(), packet.CreateScoped<IBrush>());
        Assert.Equal(typeof(Brush), packet.ScopedMappings[typeof(IBrush)]);
    }

    [Fact]
    public void Singleton_IsNotBuiltUntilSomethingAsksForIt()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        var log = packet.GetSingleton<IEventLog>();
        Assert.Equal(0, log.Count("ctor:Palette"));

        packet.GetSingleton<IPalette>();
        Assert.Equal(1, log.Count("ctor:Palette"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Singleton_CanDependOnASingletonRegisteredLater(bool dependencyRegisteredFirst)
    {
        // The old loader built singletons in registration order and failed when Canvas came before Palette.
        var collection = Build.Collection();

        if (dependencyRegisteredFirst)
        {
            collection.MapSingleton<IPalette, Palette>();
            collection.MapSingleton<ICanvas, Canvas>();
        }
        else
        {
            collection.MapSingleton<ICanvas, Canvas>();
            collection.MapSingleton<IPalette, Palette>();
        }

        using var packet = collection.GenerateModulePacket(null);

        var canvas = packet.GetSingleton<ICanvas>();

        Assert.Same(packet.GetSingleton<IPalette>(), canvas.Palette);
        Assert.Equal(["ctor:Palette", "ctor:Canvas"], packet.GetSingleton<IEventLog>().Events);
    }

    [Fact]
    public void AskingWithTheWrongLifetime_ExplainsWhatToCallInstead()
    {
        var collection = Build.Collection();
        collection.MapTransient<IBrush, Brush>();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);

        var notSingleton = Assert.Throws<ModuleException>(() => packet.GetSingleton<IBrush>());
        Assert.Contains("Fluint.Layer.Tests.IBrush is a transient module", notSingleton.Message);
        Assert.Contains("CreateTransient", notSingleton.Message);

        var notTransient = Assert.Throws<ModuleException>(() => packet.CreateTransient<IPalette>());
        Assert.Contains("Fluint.Layer.Tests.IPalette is a singleton module", notTransient.Message);
        Assert.Contains("GetSingleton", notTransient.Message);
    }

    [Fact]
    public void SingletonMappings_ListsKeysWithoutBuilding_AndBuildsOnRead()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IPalette, Palette>();
        using var packet = collection.GenerateModulePacket(null);
        var log = packet.GetSingleton<IEventLog>();

        Assert.Contains(typeof(IPalette), packet.SingletonMappings.Keys);
        Assert.Equal(0, log.Count("ctor:Palette"));

        var viaDictionary = packet.SingletonMappings[typeof(IPalette)];

        Assert.Same(packet.GetSingleton<IPalette>(), viaDictionary);
        Assert.Equal(1, log.Count("ctor:Palette"));
    }
}
