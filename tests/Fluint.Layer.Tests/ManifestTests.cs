using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.DependencyInjection;
using Xunit;

namespace Fluint.Layer.Tests;

/// <summary>moduleManifest.json: the Active flag, whole-assembly switches, and scanning a folder of DLLs.</summary>
public class ManifestTests
{
    private const string ThisAssembly = "Fluint.Layer.Tests";

    private static ModulePair Pair<TAbstraction, TImplementation>(InitializationMethod lifetime, bool active = true)
    {
        return Pair(typeof(TAbstraction), typeof(TImplementation), lifetime, active);
    }

    private static ModulePair Pair(Type abstraction, Type implementation, InitializationMethod lifetime, bool active = true)
    {
        return new ModulePair(abstraction.FullName, implementation.FullName, implementation.Assembly.FullName,
            implementation.Assembly.Location, lifetime, active);
    }

    [Fact]
    public void TwoActiveEntriesForOneInterface_LoadWithAConflict()
    {
        var manifest = new ModuleManifest(
        [
            Pair<INotifier, QuietNotifier>(InitializationMethod.Singleton),
            Pair<INotifier, LoudNotifier>(InitializationMethod.Singleton)
        ]);

        var collection = ModulesManager.LoadManifest(manifest);

        var conflict = Assert.Single(collection.Conflicts);
        Assert.Equal(typeof(LoudNotifier), conflict.Chosen);
    }

    [Fact]
    public void ActiveFalse_ChoosesTheOtherImplementation_AndThereIsNoConflict()
    {
        var manifest = new ModuleManifest(
        [
            Pair<INotifier, QuietNotifier>(InitializationMethod.Singleton),
            Pair<INotifier, LoudNotifier>(InitializationMethod.Singleton, active: false)
        ]);

        var collection = ModulesManager.LoadManifest(manifest);
        using var packet = collection.GenerateModulePacket(null);

        Assert.Empty(collection.Conflicts);
        Assert.IsType<QuietNotifier>(packet.GetSingleton<INotifier>());
    }

    [Fact]
    public void SetActive_ChoosesFromCode()
    {
        var manifest = new ModuleManifest(
        [
            Pair<INotifier, QuietNotifier>(InitializationMethod.Singleton),
            Pair<INotifier, LoudNotifier>(InitializationMethod.Singleton)
        ]);

        Assert.Equal(1, manifest.SetActive(typeof(LoudNotifier).FullName, false));
        Assert.Equal(0, manifest.SetActive("No.Such.Class", false));

        using var packet = ModulesManager.LoadManifest(manifest).GenerateModulePacket(null);
        Assert.IsType<QuietNotifier>(packet.GetSingleton<INotifier>());
    }

    [Fact]
    public void DeactivatingAnAssembly_SwitchesOffAllItsModules_AndCanBeUndone()
    {
        var manifest = new ModuleManifest(
        [
            Pair<IPalette, Palette>(InitializationMethod.Singleton),
            Pair<IBrush, Brush>(InitializationMethod.Transient),
            Pair<IPlugin, AlphaPlugin>(InitializationMethod.Instanced)
        ]);

        // Accepts the DLL name with or without ".dll", in any case. Returns how many entries it covers.
        Assert.Equal(3, manifest.DeactivateAssembly("fluint.layer.tests.DLL"));
        Assert.False(manifest.IsAssemblyActive(ThisAssembly));
        Assert.Empty(manifest.ActiveModules());

        var off = ModulesManager.LoadManifest(manifest);
        Assert.Empty(off.Registrations);
        Assert.Empty(off.Instanced);

        // The entries kept their own Active value, so switching the assembly back on restores everything.
        Assert.Equal(3, manifest.ActivateAssembly(ThisAssembly));
        var on = ModulesManager.LoadManifest(manifest);
        Assert.Equal(2, on.Registrations.Count);
        Assert.Single(on.Instanced);
    }

    [Fact]
    public void DeactivatingAnUnknownAssembly_ReturnsZero_SoATypoCanBeNoticed()
    {
        var manifest = new ModuleManifest([Pair<IPalette, Palette>(InitializationMethod.Singleton)]);

        Assert.Equal(0, manifest.DeactivateAssembly("Fluint.Layer.Testz"));
        Assert.Single(manifest.ActiveModules());
    }

    [Fact]
    public void TheLifetimeInTheManifest_OverridesTheAttribute()
    {
        // IBrush is [Initialization(Transient)], but the manifest entry says singleton (1).
        var manifest = new ModuleManifest(
        [
            Pair<IEventLog, EventLog>(InitializationMethod.Singleton),
            Pair<IBrush, Brush>(InitializationMethod.Singleton)
        ]);

        using var packet = ModulesManager.LoadManifest(manifest).GenerateModulePacket(null);

        Assert.Same(packet.GetSingleton<IBrush>(), packet.GetSingleton<IBrush>());
    }

    [Fact]
    public void StaleEntries_AreSkippedInsteadOfCrashing()
    {
        var real = Pair<IPalette, Palette>(InitializationMethod.Singleton);
        var manifest = new ModuleManifest(
        [
            real,
            real with { Implementation = "Fluint.Layer.Tests.DeletedLastWeek" },
            real with { AssemblyPath = Path.Combine(Path.GetTempPath(), "fluint-no-such-module.dll") },
            // Older manifests list abstract classes, which can never be created.
            Pair(typeof(ILeft), typeof(TwoMasters), InitializationMethod.Singleton)
        ]);

        var collection = ModulesManager.LoadManifest(manifest);

        Assert.Equal(typeof(Palette), Assert.Single(collection.Registrations).Implementation);
    }

    [Fact]
    public void Json_RoundTripsTheSwitches_AndOldFilesWithoutThemStillLoad()
    {
        var manifest = new ModuleManifest(
        [
            Pair<INotifier, QuietNotifier>(InitializationMethod.Singleton),
            Pair<INotifier, LoudNotifier>(InitializationMethod.Singleton, active: false)
        ]);
        manifest.DeactivateAssembly("Some.Backend");

        var json = JsonSerializer.Serialize(manifest);
        var loaded = JsonSerializer.Deserialize<ModuleManifest>(json);

        Assert.Equal(["Some.Backend"], loaded.InactiveAssemblies);
        Assert.Equal([true, false], loaded.Modules.Select(pair => pair.Active));

        // A manifest written before this change: lifetime 0 was called "Scoped", there is no InactiveAssemblies.
        const string old = """
                           {"Modules":[{"Abstraction":"A.IThing","Implementation":"A.Thing","Assembly":"A, Version=1.0.0.0",
                           "AssemblyPath":"/somewhere/A.dll","InitializationMethod":0,"Active":true}]}
                           """;
        var legacy = JsonSerializer.Deserialize<ModuleManifest>(old);

        Assert.Empty(legacy.InactiveAssemblies);
        Assert.Equal(InitializationMethod.Transient, legacy.Modules.Single().InitializationMethod);
        Assert.True(legacy.IsActive(legacy.Modules.Single()));
    }

    [Fact]
    public void ScanningAFolder_FindsModules_IsRepeatable_AndKeepsEarlierChoices()
    {
        // A folder that holds only a copy of this test DLL. (.NET recognises the copy as the assembly that is
        // already loaded, so the types found are the ones the tests use.)
        var testAssembly = typeof(ManifestTests).Assembly.Location;
        var manifestFolder = Path.GetDirectoryName(testAssembly);
        var modulesFolder = Path.Combine(Path.GetTempPath(), "fluint-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(modulesFolder);

        try
        {
            File.Copy(testAssembly, Path.Combine(modulesFolder, Path.GetFileName(testAssembly)));

            var first = ModulesManager.GenerateManifest(modulesFolder, null, manifestFolder);
            var again = ModulesManager.GenerateManifest(modulesFolder, null, manifestFolder);

            // Same input, same output, in the same order.
            Assert.Equal(first.Modules, again.Modules);

            var palette = first.Modules.Single(pair => pair.Implementation == typeof(Palette).FullName);
            Assert.Equal(typeof(IPalette).FullName, palette.Abstraction);
            Assert.Equal(InitializationMethod.Singleton, palette.InitializationMethod); // read from the attribute
            Assert.Equal("Fluint.Layer.Tests.dll", palette.AssemblyPath); // relative to the manifest's folder
            Assert.True(palette.Active);

            // Most specific interface, open generics, and no abstract classes.
            Assert.Equal(typeof(ICircle).FullName,
                first.Modules.Single(pair => pair.Implementation == typeof(Circle).FullName).Abstraction);
            Assert.Equal(typeof(IRepository<>).FullName,
                first.Modules.Single(pair => pair.Implementation == typeof(Repository<>).FullName).Abstraction);
            Assert.DoesNotContain(first.Modules, pair => pair.Implementation == typeof(TwoMasters).FullName);

            // Every candidate for a duplicated interface is listed as active; choosing is the user's job.
            Assert.Equal(3, first.Modules.Count(pair => pair.Abstraction == typeof(INotifier).FullName && pair.Active));

            // The user chooses, then rebuilds. The choice must survive.
            first.SetActive(typeof(LoudNotifier).FullName, false);
            first.SetActive(typeof(AardvarkNotifier).FullName, false);
            first.DeactivateAssembly("Some.Backend");

            var rebuilt = ModulesManager.GenerateManifest(modulesFolder, first, manifestFolder);

            Assert.Equal(["Some.Backend"], rebuilt.InactiveAssemblies);
            Assert.Equal(
                [typeof(QuietNotifier).FullName],
                rebuilt.Modules
                    .Where(pair => pair.Abstraction == typeof(INotifier).FullName && pair.Active)
                    .Select(pair => pair.Implementation));

            // And the rebuilt manifest loads: relative path resolved, one notifier left, so no conflict.
            var collection = ModulesManager.LoadManifest(rebuilt, manifestFolder);
            Assert.DoesNotContain(collection.Conflicts, conflict => conflict.Abstraction == typeof(INotifier));

            using var packet = collection.GenerateModulePacket(null);
            Assert.IsType<QuietNotifier>(packet.GetSingleton<INotifier>());
        }
        finally
        {
            Directory.Delete(modulesFolder, true);
        }
    }

    [Fact]
    public void ScanningAFolderThatDoesNotExist_GivesAnEmptyManifest()
    {
        var manifest = ModulesManager.GenerateManifest(Path.Combine(Path.GetTempPath(), "fluint-no-such-folder"));

        Assert.Empty(manifest.Modules);
    }
}
