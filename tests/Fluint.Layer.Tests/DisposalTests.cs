using System;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

public class DisposalTests
{
    private static ModuleCollection EngineRoom()
    {
        var collection = Build.Collection();
        // Registered "backwards" on purpose: disposal follows creation order, not registration order.
        collection.MapSingleton<IEngine, Engine>();
        collection.MapSingleton<IFuelTank, FuelTank>();
        collection.MapTransient<ISpark, Spark>();
        collection.AddInstanced<AlphaPlugin>();
        collection.AddInstanced<BetaPlugin>();
        return collection;
    }

    [Fact]
    public void Dispose_DisposesSingletonsAndInstancedModules_NewestFirst()
    {
        var packet = EngineRoom().GenerateModulePacket(null);
        var log = packet.GetSingleton<IEventLog>();

        packet.GetSingleton<IEngine>(); // builds FuelTank, then Engine
        _ = packet.GetInstances().ToArray(); // builds AlphaPlugin, then BetaPlugin

        Assert.Equal(["ctor:FuelTank", "ctor:Engine", "ctor:AlphaPlugin", "ctor:BetaPlugin"], log.Events);

        packet.Dispose();

        // Exactly the reverse. Engine goes before the FuelTank it uses.
        Assert.Equal(
            ["dispose:BetaPlugin", "dispose:AlphaPlugin", "dispose:Engine", "dispose:FuelTank"],
            log.Events.Skip(4));
    }

    [Fact]
    public void Dispose_OnlyTouchesWhatWasActuallyBuilt()
    {
        var packet = EngineRoom().GenerateModulePacket(null);
        var log = packet.GetSingleton<IEventLog>();

        packet.GetSingleton<IFuelTank>(); // Engine and the plugins are never asked for
        packet.Dispose();

        Assert.Equal(["ctor:FuelTank", "dispose:FuelTank"], log.Events);
    }

    [Fact]
    public void Dispose_LeavesTransientsToTheirOwner()
    {
        var packet = EngineRoom().GenerateModulePacket(null);
        var log = packet.GetSingleton<IEventLog>();

        var spark = packet.CreateTransient<ISpark>();
        packet.Dispose();

        Assert.Equal(0, log.Count("dispose:Spark"));
        ((IDisposable)spark).Dispose(); // whoever asked for it disposes it
        Assert.Equal(1, log.Count("dispose:Spark"));
    }

    [Fact]
    public void Dispose_Twice_DisposesEachModuleOnce()
    {
        var packet = EngineRoom().GenerateModulePacket(null);
        var log = packet.GetSingleton<IEventLog>();
        packet.GetSingleton<IEngine>();

        packet.Dispose();
        packet.Dispose();

        Assert.Equal(1, log.Count("dispose:Engine"));
        Assert.Equal(1, log.Count("dispose:FuelTank"));
    }

    [Fact]
    public void AfterDispose_ThePacketRefusesToWork()
    {
        var packet = EngineRoom().GenerateModulePacket(null);
        packet.GetSingleton<IEngine>();
        packet.Dispose();

        Assert.Throws<ObjectDisposedException>(() => packet.GetSingleton<IEngine>());
        Assert.Throws<ObjectDisposedException>(() => packet.CreateTransient<ISpark>());
        Assert.Throws<ObjectDisposedException>(() => packet.GetInstances());
    }

    [Fact]
    public void AModuleThatThrowsInDispose_DoesNotStopTheOthers()
    {
        var collection = EngineRoom();
        collection.MapSingleton<IFaulty, Faulty>();
        var packet = collection.GenerateModulePacket(null);
        var log = packet.GetSingleton<IEventLog>();

        packet.GetSingleton<IFuelTank>();
        packet.GetSingleton<IFaulty>(); // newest, so disposed first, and it throws

        var exception = Assert.Throws<AggregateException>(() => packet.Dispose());

        var failure = Assert.IsType<ModuleException>(Assert.Single(exception.InnerExceptions));
        Assert.Contains("Fluint.Layer.Tests.Faulty threw while being disposed: cannot let go", failure.Message);
        Assert.Equal(1, log.Count("dispose:FuelTank"));
    }
}
