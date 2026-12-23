using System;
using System.IO;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Runtime;
using Xunit;

namespace Fluint.Layer.Tests;

public class InstanceManagerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fluint-im-" + Guid.NewGuid().ToString("N"));
    private readonly string _manifestPath;
    private ModuleManifest _modules = new([]);

    public InstanceManagerTests()
    {
        Directory.CreateDirectory(_folder);
        _manifestPath = Path.Combine(_folder, "moduleManifest.json");
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    private static ModulePair Pair<TAbstraction, TImplementation>(InitializationMethod lifetime)
    {
        var implementation = typeof(TImplementation);
        return new ModulePair(typeof(TAbstraction).FullName, implementation.FullName,
            implementation.Assembly.FullName, implementation.Assembly.Location, lifetime);
    }

    private void UseModules(params ModulePair[] pairs)
    {
        _modules = new ModuleManifest(pairs);
    }

    private InstanceManager Manager(string[] arguments = null, Action<ModuleManifest> configure = null,
        Action<ModuleCollection> services = null)
    {
        return new InstanceManager(new StartupManifest(arguments ?? [], _manifestPath, "test"), configure, services,
            _modules);
    }

    [Fact]
    public void Kill_DisposesWhatTheRuntimesPacketBuilt_NewestFirst()
    {
        UseModules(
            Pair<IEventLog, EventLog>(InitializationMethod.Singleton),
            Pair<IEngine, Engine>(InitializationMethod.Singleton),
            Pair<IFuelTank, FuelTank>(InitializationMethod.Singleton));

        var manager = Manager();
        var id = manager.CreateInstance<TestRuntime>();
        var runtime = (TestRuntime)manager.Instances[id];
        var log = runtime.Packet.GetSingleton<IEventLog>();
        runtime.Packet.GetSingleton<IEngine>();

        manager.Kill(id);

        Assert.True(runtime.Killed);
        Assert.Equal(["ctor:FuelTank", "ctor:Engine", "dispose:Engine", "dispose:FuelTank"], log.Events);
        Assert.Throws<ObjectDisposedException>(() => runtime.Packet.GetSingleton<IEngine>());
    }

    [Fact]
    public void KillAll_DisposesEveryPacket_EvenWhenARuntimeThrowsWhileBeingKilled()
    {
        UseModules(
            Pair<IEventLog, EventLog>(InitializationMethod.Singleton),
            Pair<IFuelTank, FuelTank>(InitializationMethod.Singleton));

        var manager = Manager();
        var bad = (TestRuntime)manager.Instances[manager.CreateInstance<TestRuntime>()];
        var good = (TestRuntime)manager.Instances[manager.CreateInstance<TestRuntime>()];
        bad.ThrowOnKill = true;

        var badLog = bad.Packet.GetSingleton<IEventLog>();
        var goodLog = good.Packet.GetSingleton<IEventLog>();
        bad.Packet.GetSingleton<IFuelTank>();
        good.Packet.GetSingleton<IFuelTank>();

        Assert.Throws<InvalidOperationException>(() => manager.KillAll());

        Assert.True(good.Killed);
        Assert.Equal(1, badLog.Count("dispose:FuelTank"));
        Assert.Equal(1, goodLog.Count("dispose:FuelTank"));
    }

    [Fact]
    public void EachRuntimeGetsItsOwnPacket()
    {
        UseModules(Pair<IEventLog, EventLog>(InitializationMethod.Singleton));

        var manager = Manager();
        var one = manager.Instances[manager.CreateInstance<TestRuntime>()];
        var two = manager.Instances[manager.CreateInstance<TestRuntime>()];

        Assert.NotSame(one.Packet, two.Packet);
        Assert.NotSame(one.Packet.GetSingleton<IEventLog>(), two.Packet.GetSingleton<IEventLog>());
    }

    [Fact]
    public void ConfigureModules_RunsBeforeModulesAreLoaded_SoItCanSwitchAnAssemblyOff()
    {
        UseModules(Pair<IEventLog, EventLog>(InitializationMethod.Singleton));

        var manager = Manager(configure: manifest => manifest.DeactivateAssembly("Fluint.Layer.Tests"));
        var runtime = manager.Instances[manager.CreateInstance<TestRuntime>()];

        Assert.False(runtime.Packet.IsRegistered(typeof(IEventLog)));
        // The runtime sees the manifest as configured.
        Assert.False(runtime.ModuleManifest.IsAssemblyActive("Fluint.Layer.Tests"));
    }

    [Fact]
    public void ConfigureServices_GivesModulesAnObjectTheHostBuilt_AndKillLeavesItAlone()
    {
        UseModules(Pair<IReportService, ReportService>(InitializationMethod.Singleton));

        // The host opens its database first, then hands it to the modules.
        var database = new HostDatabase();
        var manager = Manager(services: services => services.AddInstance<IHostDatabase>(database));

        var one = manager.Instances[manager.CreateInstance<TestRuntime>()];
        var two = manager.Instances[manager.CreateInstance<TestRuntime>()];
        var report = one.Packet.GetSingleton<IReportService>();

        Assert.Same(database, report.Database);
        Assert.Same(database, two.Packet.Resolve<IHostDatabase>()); // one object for every runtime

        manager.KillAll();

        Assert.True(report.Disposed);
        Assert.False(database.Disposed);
    }

    [Fact]
    public void ConfigureServices_BeatsAModuleFromTheManifestForTheSameType()
    {
        UseModules(Pair<IClock, SystemClock>(InitializationMethod.Singleton));

        var clock = new FixedClock();
        var manager = Manager(services: services => services.AddInstance<IClock>(clock));
        var runtime = manager.Instances[manager.CreateInstance<TestRuntime>()];

        Assert.Same(clock, runtime.Packet.GetSingleton<IClock>());
    }

    [Theory]
    [InlineData("--disable-module", "Fluint.Layer.Tests")]
    [InlineData("--DISABLE-MODULE=Other.Thing,Fluint.Layer.Tests.dll", null)]
    public void DisableModuleArgument_SwitchesAnAssemblyOffForThisRun(string first, string second)
    {
        UseModules(Pair<IEventLog, EventLog>(InitializationMethod.Singleton));

        var arguments = new[] { "app", first, second }.Where(argument => argument is not null).ToArray();
        var manager = Manager(arguments);
        var runtime = manager.Instances[manager.CreateInstance<TestRuntime>()];

        Assert.False(runtime.Packet.IsRegistered(typeof(IEventLog)));
    }

    [Theory]
    [InlineData("--rebuild")]
    [InlineData("--safe-mode")]
    public void NoManifestFileIsWritten_BecauseEveryStartScansTheModules(string argument)
    {
        Manager(["app", argument]);

        Assert.False(File.Exists(_manifestPath));
    }

    [Fact]
    public void AnOldManifestFile_IsLeftAlone_WhenTheHostHasNoDatabaseToPutItsChoicesIn()
    {
        File.WriteAllText(_manifestPath, "{ this is not json");

        Manager();

        Assert.Equal("{ this is not json", File.ReadAllText(_manifestPath));
    }

    public sealed class TestRuntime : IRuntime
    {
        public bool Killed { get; private set; }
        public bool ThrowOnKill { get; set; }

        public int Id { get; private set; }
        public StartupManifest StartupManifest { get; private set; }
        public ModuleManifest ModuleManifest { get; private set; }
        public ModulePacket Packet { get; private set; }
        public InstanceManager Parent { get; private set; }

        public void Create(int id, StartupManifest startupManifest, ModuleManifest moduleManifest, ModulePacket packet,
            InstanceManager parent)
        {
            Id = id;
            StartupManifest = startupManifest;
            ModuleManifest = moduleManifest;
            Packet = packet;
            Parent = parent;
        }

        public void Start()
        {
        }

        public void Kill()
        {
            Killed = true;

            if (ThrowOnKill)
            {
                throw new InvalidOperationException("runtime refused to die");
            }
        }
    }
}
