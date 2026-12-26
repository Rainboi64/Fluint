//
// Lab.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Fluint.Layer;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Modularity;
using Fluint.Layer.Runtime;
using Fluint.Storage;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

// The container, component types and console are shared by the whole process, so the tests take turns.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Fluint.Modularity.Tests;

/// <summary>A running Fluint with a real database and an empty module source folder, for one test.</summary>
public sealed class Lab : IDisposable
{
    public const string Module = "Test.Module";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray());

    private readonly Action<ModuleCollection>? _services;

    public Lab(Action<ModuleCollection>? services = null)
    {
        _services = services;
        Folder = Directory.CreateTempSubdirectory("fluint-hotswap-").FullName;
        Source = Directory.CreateDirectory(Path.Combine(Folder, "source")).FullName;
        Start();
        Journal.Take();
    }

    public string Folder
    {
        get;
    }

    public string Source
    {
        get;
    }

    public ApplicationDatabase Database
    {
        get;
        private set;
    } = null!;

    public InstanceManager Manager
    {
        get;
        private set;
    } = null!;

    public ModulePacket Packet
    {
        get;
        private set;
    } = null!;

    public IModuleSwapper Swapper => Packet.Resolve<IModuleSwapper>();

    /// <summary>Null when the program was started in safe mode.</summary>
    public ModuleStore Store
    {
        get;
        private set;
    } = null!;

    /// <summary>Loads a real module, but from the module store, so that it can leave again.</summary>
    public void Load(string module, string note = "1")
    {
        var version = Store.AddVersion(module, new Dictionary<string, byte[]>
        {
            [$"{module}.dll"] = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "swapped", $"{module}.dll")),
            ["note.txt"] = Encoding.UTF8.GetBytes(note)
        });
        var report = Swapper.Swap(module, version);
        Assert.True(report.Succeeded, report.ToString());
        Assert.True(report.Unload?.Collected != false, report.ToString());
    }

    /// <summary>Starts the program again. Without a <see cref="Stop" /> before it, that is a start after a crash.</summary>
    public void Start(params string[] arguments)
    {
        Database = ApplicationDatabase.Open(Path.Combine(Folder, "state.db"));
        Manager = new InstanceManager(
            new StartupManifest(["app", HotSwapOptions.HotSwapArgument, Source, .. arguments],
                Path.Combine(Folder, "moduleManifest.json"), "test"),
            configureServices: services =>
            {
                Database.RegisterWith(services);
                services.AddModule(typeof(Fluint.Tasks.Base.Background));
                _services?.Invoke(services);
            });
        Packet = Manager.Instances[Manager.CreateInstance<TestRuntime>()].Packet;
        Store = Packet.IsRegistered(typeof(ModuleStore)) ? Packet.Resolve<ModuleStore>() : null!;
    }

    /// <summary>Ends the program in an orderly way.</summary>
    public void Stop()
    {
        Manager.KillAll();
        Crash();
    }

    /// <summary>Lets go of the files, as the operating system does when a process dies.</summary>
    public void Crash()
    {
        Store?.Dispose();
        Database.Dispose();
    }

    public void Dispose()
    {
        try
        {
            Packet.Dispose();
        }
        finally
        {
            Database.Dispose();
            Directory.Delete(Folder, true);
        }
    }

    public int Add(string source, string module = Module, bool declareLive = true)
    {
        return Store.AddVersion(module,
            new Dictionary<string, byte[]> { [module + ".dll"] = Compile(module, source, declareLive) });
    }

    /// <summary>Compiles a version, swaps it in and expects that to work, including the unloading.</summary>
    public SwapReport Swap(string source, string module = Module)
    {
        var report = Swapper.Swap(module, Add(source, module));
        Assert.True(report.Succeeded, report.ToString());
        Assert.True(report.Unload?.Collected != false, report.ToString());
        return report;
    }

    public static byte[] Compile(string assembly, string source, bool declareLive = true,
        IEnumerable<MetadataReference>? references = null)
    {
        var text = """
                   using System;
                   using System.Collections.Generic;
                   using System.Threading;
                   using Fluint.Layer;
                   using Fluint.Layer.DependencyInjection;
                   using Fluint.Layer.Ecs;
                   using Fluint.Layer.Jobs;
                   using Fluint.Layer.Modularity;
                   using Fluint.Modularity.Tests;

                   """ + (declareLive ? "[assembly: ModuleSwap(SwapLevel.Live, \"test\")]\n" : "") + source;

        var compilation = CSharpCompilation.Create(assembly, [CSharpSyntaxTree.ParseText(text)],
            references ?? References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true,
                optimizationLevel: OptimizationLevel.Release));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return stream.ToArray();
    }

    public static MetadataReference[] AllReferences => References.Value;

    public sealed class TestRuntime : IRuntime
    {
        public int Id { get; private set; }
        public StartupManifest StartupManifest { get; private set; }
        public ModuleManifest ModuleManifest { get; private set; } = null!;
        public ModulePacket Packet { get; private set; } = null!;
        public InstanceManager Parent { get; private set; } = null!;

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
        }
    }
}
