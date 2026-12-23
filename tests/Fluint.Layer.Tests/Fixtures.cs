using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Fluint.Layer.DependencyInjection;

// Every interface and class in this file lives in the test assembly, not in Fluint.Layer. That they compile at
// all proves [Initialization] can be used by a module written outside Fluint.Layer.
//
// Rule for this file: every non-abstract class that implements a module interface must be a valid module,
// because ManifestTests scans this whole assembly the way the real loader scans a DLL. Classes that are
// deliberately broken (two unrelated module interfaces) are abstract, so the scan skips them.

namespace Fluint.Layer.Tests;

// ---------------------------------------------------------------------------------------------------------
// A shared notebook. Fixtures write "ctor:X" / "dispose:X" into it so tests can see what was built and when.
// It is a singleton, so every packet has its own and tests cannot disturb each other.
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Singleton)]
public interface IEventLog : IModule
{
    IReadOnlyList<string> Events { get; }
    void Add(string entry);
    int Count(string entry);
}

public sealed class EventLog : IEventLog
{
    private readonly ConcurrentQueue<string> _events = new();

    public IReadOnlyList<string> Events => _events.ToArray();

    public void Add(string entry)
    {
        _events.Enqueue(entry);
    }

    public int Count(string entry)
    {
        return _events.Count(e => e == entry);
    }
}

// ---------------------------------------------------------------------------------------------------------
// Lifetimes
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Transient)]
public interface IBrush : IModule
{
}

public sealed class Brush : IBrush
{
    public Brush(IEventLog log)
    {
        log.Add("ctor:Brush");
    }
}

/// <summary>Declared with the old name on purpose: Scoped must keep meaning Transient.</summary>
[Initialization(InitializationMethod.Scoped)]
public interface IPencil : IModule
{
}

public sealed class Pencil : IPencil
{
}

[Initialization(InitializationMethod.Singleton)]
public interface IPalette : IModule
{
}

public sealed class Palette : IPalette
{
    public Palette(IEventLog log)
    {
        log.Add("ctor:Palette");
    }
}

[Initialization(InitializationMethod.Singleton)]
public interface ICanvas : IModule
{
    IPalette Palette { get; }
}

/// <summary>A singleton that needs another singleton.</summary>
public sealed class Canvas : ICanvas
{
    public Canvas(IPalette palette, IEventLog log)
    {
        Palette = palette;
        log.Add("ctor:Canvas");
    }

    public IPalette Palette { get; }
}

// ---------------------------------------------------------------------------------------------------------
// Circular dependencies
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Singleton)]
public interface IChicken : IModule
{
}

[Initialization(InitializationMethod.Singleton)]
public interface IEgg : IModule
{
}

[Initialization(InitializationMethod.Singleton)]
public interface IFarm : IModule
{
}

public sealed class Chicken : IChicken
{
    public Chicken(IEgg egg)
    {
    }
}

public sealed class Egg : IEgg
{
    public Egg(IChicken chicken)
    {
    }
}

public sealed class Farm : IFarm
{
    public Farm(IChicken chicken)
    {
    }
}

[Initialization(InitializationMethod.Singleton)]
public interface IPing : IModule
{
}

[Initialization(InitializationMethod.Singleton)]
public interface IPong : IModule
{
}

/// <summary>The circle goes through constructor bodies (the style most Fluint modules use), not parameters.</summary>
public sealed class Ping : IPing
{
    public Ping(ModulePacket packet)
    {
        packet.GetSingleton<IPong>();
    }
}

public sealed class Pong : IPong
{
    public Pong(ModulePacket packet)
    {
        packet.GetSingleton<IPing>();
    }
}

[Initialization(InitializationMethod.Transient)]
public interface IYin : IModule
{
}

[Initialization(InitializationMethod.Transient)]
public interface IYang : IModule
{
}

public sealed class Yin : IYin
{
    public Yin(IYang yang)
    {
    }
}

public sealed class Yang : IYang
{
    public Yang(IYin yin)
    {
    }
}

[Initialization(InitializationMethod.Singleton)]
public interface IDepthCounter : IModule
{
    int Next();
}

public sealed class DepthCounter : IDepthCounter
{
    private int _value;

    public int Next()
    {
        return Interlocked.Increment(ref _value);
    }
}

[Initialization(InitializationMethod.Transient)]
public interface ITreeNode : IModule
{
    ITreeNode Child { get; }
}

/// <summary>Builds itself inside itself, but stops after five levels. Legal, and must not be called a circle.</summary>
public sealed class TreeNode : ITreeNode
{
    public TreeNode(ModulePacket packet, IDepthCounter counter)
    {
        if (counter.Next() < 5)
        {
            Child = packet.CreateTransient<ITreeNode>();
        }
    }

    public ITreeNode Child { get; }
}

[Initialization(InitializationMethod.Transient)]
public interface IRunaway : IModule
{
}

/// <summary>Builds itself inside itself and never stops.</summary>
public sealed class Runaway : IRunaway
{
    public Runaway(ModulePacket packet)
    {
        packet.CreateTransient<IRunaway>();
    }
}

// ---------------------------------------------------------------------------------------------------------
// Generics
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Transient)]
public interface IRepository<T> : IModule
{
    Type ItemType { get; }
}

public sealed class Repository<T> : IRepository<T>
{
    public Type ItemType => typeof(T);
}

[Initialization(InitializationMethod.Singleton)]
public interface ICache<T> : IModule
{
}

public sealed class Cache<T> : ICache<T>
{
}

// ---------------------------------------------------------------------------------------------------------
// Duplicates: three classes for one singleton interface
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Singleton)]
public interface INotifier : IModule
{
}

/// <summary>First in the alphabet, but internal: a public class must beat it.</summary>
internal sealed class AardvarkNotifier : INotifier
{
}

public sealed class LoudNotifier : INotifier
{
}

public sealed class QuietNotifier : INotifier
{
}

// ---------------------------------------------------------------------------------------------------------
// Missing implementation
// ---------------------------------------------------------------------------------------------------------

/// <summary>Nothing implements this.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IUnplugged : IModule
{
}

[Initialization(InitializationMethod.Transient)]
public interface ILamp : IModule
{
}

public sealed class Lamp : ILamp
{
    public Lamp(IUnplugged power)
    {
    }
}

// ---------------------------------------------------------------------------------------------------------
// Constructor choice. Plain classes, built with packet.CreateInstance<T>().
// ---------------------------------------------------------------------------------------------------------

public sealed class TwoConstructors
{
    public TwoConstructors(IPalette palette)
    {
        Used = "(IPalette)";
    }

    public TwoConstructors(IPalette palette, IEventLog log)
    {
        Used = "(IPalette, IEventLog)";
    }

    public string Used { get; }
}

public sealed class OneUsableConstructor
{
    public OneUsableConstructor(IUnplugged power, IPalette palette, IEventLog log)
    {
        Used = "(IUnplugged, IPalette, IEventLog)";
    }

    public OneUsableConstructor(IPalette palette)
    {
        Used = "(IPalette)";
    }

    public string Used { get; }
}

public sealed class TiedConstructors
{
    public TiedConstructors(IPalette palette)
    {
    }

    public TiedConstructors(IEventLog log)
    {
    }
}

public sealed class NoPublicConstructor
{
    private NoPublicConstructor()
    {
    }
}

public sealed class NeedsNumber
{
    public NeedsNumber(int size)
    {
    }
}

public sealed class HasOptionalNumber
{
    public HasOptionalNumber(IPalette palette, int size = 7)
    {
        Size = size;
    }

    public int Size { get; }
}

public sealed class Explodes
{
    public Explodes()
    {
        throw new InvalidOperationException("boom");
    }
}

// ---------------------------------------------------------------------------------------------------------
// Which interface is a class registered under?
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Transient)]
public interface IShape : IModule
{
}

/// <summary>More specific than IShape, and both carry the attribute. Like INode : IComponent in Fluint.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface ICircle : IShape
{
}

public sealed class Circle : ICircle
{
}

public interface IUntagged : IModule
{
}

public interface IAlsoUntagged : IModule
{
}

[Initialization(InitializationMethod.Singleton)]
public interface ITagged : IModule
{
}

public sealed class TaggedAndUntagged : IUntagged, ITagged
{
}

public sealed class OnlyUntagged : IUntagged
{
}

[Initialization(InitializationMethod.Singleton)]
public interface ILeft : IModule
{
}

[Initialization(InitializationMethod.Transient)]
public interface IRight : IModule
{
}

/// <summary>Ambiguous on purpose. Abstract so the assembly scan in ManifestTests skips it.</summary>
public abstract class TwoMasters : ILeft, IRight
{
}

/// <summary>Ambiguous on purpose. Abstract so the assembly scan in ManifestTests skips it.</summary>
public abstract class TwoUntaggedMasters : IUntagged, IAlsoUntagged
{
}

// ---------------------------------------------------------------------------------------------------------
// Instanced modules
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Instanced)]
public interface IPlugin : IModule
{
}

[Initialization(InitializationMethod.Instanced)]
public interface ICommand : IModule
{
}

public sealed class AlphaPlugin : IPlugin, IDisposable
{
    private readonly IEventLog _log;

    public AlphaPlugin(IEventLog log)
    {
        _log = log;
        _log.Add("ctor:AlphaPlugin");
    }

    public void Dispose()
    {
        _log.Add("dispose:AlphaPlugin");
    }
}

/// <summary>Two unrelated instanced interfaces. Allowed: instanced modules are found by type, not by key.</summary>
public sealed class BetaPlugin : IPlugin, ICommand, IDisposable
{
    private readonly IEventLog _log;

    public BetaPlugin(IEventLog log)
    {
        _log = log;
        Thread.Sleep(20);
        _log.Add("ctor:BetaPlugin");
    }

    public void Dispose()
    {
        _log.Add("dispose:BetaPlugin");
    }
}

// ---------------------------------------------------------------------------------------------------------
// Disposal
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Singleton)]
public interface IFuelTank : IModule
{
}

[Initialization(InitializationMethod.Singleton)]
public interface IEngine : IModule
{
    IFuelTank Tank { get; }
}

[Initialization(InitializationMethod.Transient)]
public interface ISpark : IModule
{
}

[Initialization(InitializationMethod.Singleton)]
public interface IFaulty : IModule
{
}

public sealed class FuelTank : IFuelTank, IDisposable
{
    private readonly IEventLog _log;

    public FuelTank(IEventLog log)
    {
        _log = log;
        Thread.Sleep(20);
        _log.Add("ctor:FuelTank");
    }

    public void Dispose()
    {
        _log.Add("dispose:FuelTank");
    }
}

/// <summary>Needs the tank, so the tank is finished first and must be disposed last.</summary>
public sealed class Engine : IEngine, IDisposable
{
    private readonly IEventLog _log;

    public Engine(IFuelTank tank, IEventLog log)
    {
        Tank = tank;
        _log = log;
        _log.Add("ctor:Engine");
    }

    public IFuelTank Tank { get; }

    public void Dispose()
    {
        _log.Add("dispose:Engine");
    }
}

public sealed class Spark : ISpark, IDisposable
{
    private readonly IEventLog _log;

    public Spark(IEventLog log)
    {
        _log = log;
    }

    public void Dispose()
    {
        _log.Add("dispose:Spark");
    }
}

public sealed class Faulty : IFaulty, IDisposable
{
    public void Dispose()
    {
        throw new InvalidOperationException("cannot let go");
    }
}

// ---------------------------------------------------------------------------------------------------------
// Threads
// ---------------------------------------------------------------------------------------------------------

[Initialization(InitializationMethod.Singleton)]
public interface ISlowService : IModule
{
}

/// <summary>A slow constructor makes it very likely that several threads are inside the "create it" path at once.</summary>
public sealed class SlowService : ISlowService
{
    public SlowService(IEventLog log)
    {
        log.Add("ctor:SlowService");
        Thread.Sleep(100);
    }
}

// ---------------------------------------------------------------------------------------------------------
// Host instances: objects the host builds itself and registers with ModuleCollection.AddInstance
// ---------------------------------------------------------------------------------------------------------

/// <summary>A host service. Deliberately not an IModule and without [Initialization]: no scan finds it.</summary>
public interface IHostDatabase
{
    bool Disposed { get; }
}

public sealed class HostDatabase : IHostDatabase, IDisposable
{
    public bool Disposed { get; private set; }

    public void Dispose()
    {
        Disposed = true;
    }
}

[Initialization(InitializationMethod.Singleton)]
public interface IReportService : IModule
{
    IHostDatabase Database { get; }
    bool Disposed { get; }
}

/// <summary>A singleton module that receives the host's object as a constructor parameter.</summary>
public sealed class ReportService : IReportService, IDisposable
{
    public ReportService(IHostDatabase database)
    {
        Database = database;
    }

    public IHostDatabase Database { get; }
    public bool Disposed { get; private set; }

    public void Dispose()
    {
        Disposed = true;
    }
}

[Initialization(InitializationMethod.Transient)]
public interface IQuery : IModule
{
    IHostDatabase Database { get; }
}

/// <summary>A transient module that receives the host's object as a constructor parameter.</summary>
public sealed class Query : IQuery
{
    public Query(IHostDatabase database)
    {
        Database = database;
    }

    public IHostDatabase Database { get; }
}

/// <summary>A module interface that the host may also provide an instance for.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IClock : IModule
{
}

/// <summary>The module a scan would find for IClock.</summary>
public sealed class SystemClock : IClock
{
}

/// <summary>What the host registers for IClock instead.</summary>
public sealed class FixedClock : IClock
{
}

internal static class Build
{
    /// <summary>A collection that already knows the event log, which almost every fixture needs.</summary>
    public static ModuleCollection Collection()
    {
        var collection = new ModuleCollection();
        collection.MapSingleton<IEventLog, EventLog>();
        return collection;
    }
}
