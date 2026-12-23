using System;
using System.Collections.Generic;
using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

/// <summary>
///     Objects the host builds before the modules load (a database, for example) and registers with
///     <see cref="ModuleCollection.AddInstance(Type, object)" />.
/// </summary>
public class HostInstanceTests
{
    private const string N = "Fluint.Layer.Tests.";

    private static ModuleCollection CollectionWith(IHostDatabase database)
    {
        var collection = Build.Collection();
        collection.MapSingleton<IReportService, ReportService>();
        collection.MapTransient<IQuery, Query>();
        collection.AddInstance<IHostDatabase>(database);
        return collection;
    }

    // --- resolving ----------------------------------------------------------------------------------------

    [Fact]
    public void AHostInstance_IsGivenToTheConstructorOfASingleton()
    {
        var database = new HostDatabase();
        using var packet = CollectionWith(database).GenerateModulePacket(null);

        Assert.Same(database, packet.GetSingleton<IReportService>().Database);
    }

    [Fact]
    public void AHostInstance_IsGivenToTheConstructorOfATransient_TheSameObjectEveryTime()
    {
        var database = new HostDatabase();
        using var packet = CollectionWith(database).GenerateModulePacket(null);

        var first = packet.CreateTransient<IQuery>();
        var second = packet.CreateTransient<IQuery>();

        Assert.NotSame(first, second); // the queries are transient
        Assert.Same(database, first.Database); // the database is not
        Assert.Same(database, second.Database);
    }

    [Fact]
    public void AHostInstance_ResolvesDirectly_TheSameObjectEveryTime()
    {
        // IHostDatabase does not derive from IModule and has no [Initialization] attribute.
        Assert.False(typeof(IModule).IsAssignableFrom(typeof(IHostDatabase)));

        var database = new HostDatabase();
        using var packet = CollectionWith(database).GenerateModulePacket(null);

        Assert.Same(database, packet.Resolve<IHostDatabase>());
        Assert.Same(database, packet.Resolve<IHostDatabase>());
        Assert.Same(database, packet.Resolve(typeof(IHostDatabase)));
        Assert.Same(database, packet.FetchAndCreateInstance(typeof(IHostDatabase)));
        Assert.True(packet.IsRegistered(typeof(IHostDatabase)));
    }

    [Fact]
    public void AHostInstance_IsSharedByEveryPacketOfTheCollection()
    {
        // A singleton module is one per packet. A host instance is one for the whole host.
        var database = new HostDatabase();
        var collection = CollectionWith(database);
        using var one = collection.GenerateModulePacket(null);
        using var two = collection.GenerateModulePacket(null);

        Assert.NotSame(one.GetSingleton<IReportService>(), two.GetSingleton<IReportService>());
        Assert.Same(one.Resolve<IHostDatabase>(), two.Resolve<IHostDatabase>());
    }

    [Fact]
    public void AHostInstance_CanBeRegisteredUnderAConcreteClass()
    {
        var database = new HostDatabase();
        var collection = Build.Collection();
        collection.AddInstance(typeof(HostDatabase), database);
        using var packet = collection.GenerateModulePacket(null);

        // Without the registration the packet would build a new HostDatabase for this request.
        Assert.Same(database, packet.Resolve<HostDatabase>());
    }

    [Fact]
    public void AnInstanceAddedAfterAPacketWasGenerated_DoesNotReachThatPacket()
    {
        var collection = Build.Collection();
        using var early = collection.GenerateModulePacket(null);

        collection.AddInstance<IHostDatabase>(new HostDatabase());
        using var late = collection.GenerateModulePacket(null);

        Assert.False(early.IsRegistered(typeof(IHostDatabase)));
        Assert.True(late.IsRegistered(typeof(IHostDatabase)));
    }

    // --- ownership ----------------------------------------------------------------------------------------

    [Fact]
    public void AHostInstance_IsNotDisposedWithThePacket_ButTheModulesThatUseItAre()
    {
        var database = new HostDatabase();
        var packet = CollectionWith(database).GenerateModulePacket(null);
        var report = packet.GetSingleton<IReportService>();
        packet.Resolve<IHostDatabase>();

        packet.Dispose();

        Assert.True(report.Disposed); // the packet built it, so the packet disposed it
        Assert.False(database.Disposed); // the host built it, so it is still the host's to dispose

        database.Dispose();
        Assert.True(database.Disposed);
    }

    // --- a module and a host instance for the same type ---------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenAModuleImplementsTheSameType_TheHostInstanceWins_WhicheverWasRegisteredFirst(bool instanceFirst)
    {
        var clock = new FixedClock();
        var collection = Build.Collection();

        if (instanceFirst)
        {
            collection.AddInstance<IClock>(clock);
            collection.MapSingleton<IClock, SystemClock>();
        }
        else
        {
            collection.MapSingleton<IClock, SystemClock>();
            collection.AddInstance<IClock>(clock);
        }

        using var packet = collection.GenerateModulePacket(null);

        Assert.Same(clock, packet.Resolve<IClock>());
        Assert.Same(clock, packet.GetSingleton<IClock>());
        // The losing module is not offered through the older dictionaries either.
        Assert.DoesNotContain(typeof(IClock), packet.SingletonMappings.Keys);
        Assert.DoesNotContain(collection.Registrations, registration => registration.Abstraction == typeof(IClock));
    }

    [Fact]
    public void WhenAModuleImplementsTheSameType_TheConflictNamesBoth()
    {
        var collection = Build.Collection();
        collection.MapSingleton<IClock, SystemClock>();
        collection.AddInstance<IClock>(new FixedClock());

        var conflict = Assert.Single(collection.Conflicts);

        Assert.True(conflict.ChosenIsHostInstance);
        Assert.Equal(typeof(IClock), conflict.Abstraction);
        Assert.Equal(typeof(FixedClock), conflict.Chosen);
        Assert.Equal([typeof(SystemClock)], conflict.Ignored);

        var message = conflict.ToString();
        Assert.Contains($"The host registered an instance ({N}FixedClock) for {N}IClock", message);
        Assert.Contains($"{N}SystemClock [Fluint.Layer.Tests]", message);
        Assert.Contains("Using the host's instance", message);
    }

    [Fact]
    public void AHostInstanceWithNoCompetingModule_IsNotAConflict()
    {
        Assert.Empty(CollectionWith(new HostDatabase()).Conflicts);
    }

    [Fact]
    public void AHostInstanceForATransientInterface_CannotBeCreatedAgain()
    {
        var collection = Build.Collection();
        collection.MapTransient<IBrush, Brush>();
        var brush = new Brush(new EventLog());
        collection.AddInstance<IBrush>(brush);
        using var packet = collection.GenerateModulePacket(null);

        Assert.Same(brush, packet.Resolve<IBrush>());

        var exception = Assert.Throws<ModuleException>(() => packet.CreateTransient<IBrush>());
        Assert.Contains($"the host registered an instance ({N}Brush) for {N}IBrush", exception.Message);
    }

    // --- what is rejected ---------------------------------------------------------------------------------

    [Fact]
    public void ANullInstance_IsRejected()
    {
        var collection = Build.Collection();

        Assert.Throws<ArgumentNullException>(() => collection.AddInstance<IHostDatabase>(null));
        Assert.Throws<ArgumentNullException>(() => collection.AddInstance(typeof(IHostDatabase), null));
        Assert.Throws<ArgumentNullException>(() => collection.AddInstance(null, new HostDatabase()));
        Assert.Empty(collection.HostInstances);
    }

    [Fact]
    public void AnInstanceOfTheWrongType_IsRejected()
    {
        var collection = Build.Collection();

        var exception = Assert.Throws<ArgumentException>(
            () => collection.AddInstance(typeof(IHostDatabase), new FixedClock()));

        Assert.Contains($"The instance is a {N}FixedClock, which is not a {N}IHostDatabase", exception.Message);
    }

    [Fact]
    public void TypesThatCannotBeAKey_AreRejected()
    {
        var collection = Build.Collection();

        Assert.Throws<ArgumentException>(() => collection.AddInstance(typeof(IRepository<>), new Repository<int>()));
        Assert.Throws<ArgumentException>(() => collection.AddInstance(typeof(int), 5));
        Assert.Throws<ArgumentException>(
            () => collection.AddInstance(typeof(IEnumerable<IModule>), new List<IModule>()));
    }

    [Fact]
    public void ASecondDifferentInstanceForTheSameType_IsRejected_TheSameOneAgainIsFine()
    {
        var database = new HostDatabase();
        var collection = Build.Collection();
        collection.AddInstance<IHostDatabase>(database);

        collection.AddInstance<IHostDatabase>(database); // same object: nothing to decide

        var exception = Assert.Throws<ArgumentException>(
            () => collection.AddInstance<IHostDatabase>(new HostDatabase()));
        Assert.Contains($"is already registered for {N}IHostDatabase", exception.Message);
        Assert.Same(database, collection.HostInstances[typeof(IHostDatabase)]);
    }

    [Fact]
    public void AModuleThatNeedsAHostServiceNobodyRegistered_SaysSo()
    {
        var collection = Build.Collection();
        collection.MapTransient<IQuery, Query>();
        using var packet = collection.GenerateModulePacket(null);

        var exception = Assert.Throws<ModuleException>(() => packet.CreateTransient<IQuery>());

        Assert.StartsWith($"Nothing can supply {N}IHostDatabase.", exception.Message);
        Assert.Contains($"parameter 'database' of the constructor of {N}Query", exception.Message);
        Assert.Contains("ModuleCollection.AddInstance", exception.Message);
    }
}
