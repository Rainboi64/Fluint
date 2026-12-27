//
// AllModulesTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Runtime;
using Fluint.Storage;
using Xunit;

namespace Fluint.Startup.Tests;

/// <summary>What only shows when all modules of the program are together. The other test projects have a few of them each.</summary>
public class AllModulesTests
{
    [Fact]
    public void ANormalStart_WarnsAboutNothing()
    {
        var modules = Directory.GetFiles(AppContext.BaseDirectory, "Fluint.*.dll")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name is not ("Fluint.Layer" or "Fluint.Startup.Tests"))
            .Select(name => Assembly.Load(name!)).ToList();
        Assert.Contains(modules, module => module.GetName().Name == "Fluint.Editor.Map");
        Assert.Contains(modules, module => module.GetName().Name == "Fluint.Graphics.API.Common");

        var folder = Directory.CreateTempSubdirectory("fluint-startup-");
        var said = new StringWriter();
        var before = Console.Out;
        Console.SetOut(said);
        try
        {
            using var storage = ApplicationDatabase.Open(Path.Combine(folder.FullName, "fluint.db"));
            var manager = new InstanceManager(new StartupManifest([], "", "test"), configureServices: services =>
            {
                storage.RegisterWith(services);
                LevelFileStore.RegisterWith(services, []);
            }, builtIn: modules);
            var id = manager.CreateInstance<Program>();

            // Also what is only found out when they are created.
            Assert.NotEmpty(((Program)manager.Instances[id]).Packet.GetInstances());
            manager.KillAll();
        }
        finally
        {
            Console.SetOut(before);
            folder.Delete(true);
        }

        Assert.Equal("", said.ToString());
    }

    private sealed class Program : IRuntime
    {
        public int Id { get; private set; }

        public InstanceManager Parent { get; private set; } = null!;

        public StartupManifest StartupManifest { get; private set; }

        public ModuleManifest ModuleManifest { get; private set; } = null!;

        public ModulePacket Packet { get; private set; } = null!;

        public void Create(int id, StartupManifest startupManifest, ModuleManifest moduleManifest, ModulePacket packet, InstanceManager parent)
        {
            (Id, StartupManifest, ModuleManifest, Packet, Parent) = (id, startupManifest, moduleManifest, packet, parent);
        }

        public void Start()
        {
        }

        public void Kill()
        {
        }
    }
}
