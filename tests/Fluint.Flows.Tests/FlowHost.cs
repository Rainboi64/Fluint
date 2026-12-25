//
// FlowHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Runtime;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Storage;
using Xunit;

// Some tests measure how many cores are used, and all of them want the cores.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Fluint.Flows.Tests;

/// <summary>The flows as the program sees them: found by scanning a folder of DLLs and reached through contracts only.</summary>
internal sealed class FlowHost : IDisposable
{
    private static readonly Lazy<ModuleManifest> Manifest = new(() => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")));
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-flows-").FullName;

    /// <param name="services">More modules, such as boxes that only a test has.</param>
    /// <param name="limits">Those of the settings, for whoever does not say others.</param>
    public FlowHost(Action<ModuleCollection>? services = null, PatientLimits? limits = null)
    {
        Workspace = new LevelWorkspace(_folder);
        Modules = ModulesManager.LoadManifest(Manifest.Value, configure: collection =>
        {
            collection.AddInstance<ILevelFileStore>(new LevelFileStore());
            collection.AddInstance(Workspace);
            collection.AddInstance<IConfigurationManager>(limits ?? new PatientLimits());
            services?.Invoke(collection);
        });
        Packet = Modules.GenerateModulePacket(null);
        Level = Packet.GetSingleton<ILevelDocuments>().Create();
        Workspace.Documents.Add(Level);
        Workspace.Current = Level;
        Session = Level.OpenSession("tester", LevelUserKind.Agent);
    }

    public LevelWorkspace Workspace { get; }

    public ModuleCollection Modules { get; }

    public ModulePacket Packet { get; }

    public LevelDocument Level { get; }

    public LevelSession Session { get; }

    public IFlowRunner Runner => Packet.GetSingleton<IFlowRunner>();

    public IFlowFormat Format => Packet.GetSingleton<IFlowFormat>();

    public ILevelEditor Editor => Packet.GetSingleton<ILevelEditor>();

    public IVirtualFileSystem Project => Packet.GetSingleton<IVirtualFileSystem>();

    public void Dispose()
    {
        Packet.Dispose();
        Directory.Delete(_folder, true);
    }

    public FlowDocument Read(string text)
    {
        return Format.Read("flows/test.flow", Encoding.UTF8.GetBytes(text));
    }

    public void Write(string path, string text)
    {
        Project.Write(path, Encoding.UTF8.GetBytes(text));
    }

    public void Do(string json)
    {
        var result = Editor.ExecuteJson(Session, json);
        Assert.True(result.Ok, result.Error?.Message);
    }

    /// <summary>Starts paused, so that a test says itself how many ticks there are.</summary>
    public FlowStatus Start(string text, long seed = 1, int? cores = null, FlowLimits? limits = null, bool keepOnError = false)
    {
        return Runner.Start(Session, new FlowStart
        {
            Path = "flows/test.flow", Flow = Read(text), Seed = seed, Cores = cores, Speed = 0, Ticks = 0, Limits = limits, KeepOnError = keepOnError
        });
    }

    public FlowStatus Step(int ticks)
    {
        Runner.Step(Level, ticks);
        return Wait();
    }

    public FlowStatus Wait()
    {
        var status = Runner.Wait(Level, Patient.Limit);
        Assert.True(status.HasEnded || status.State == FlowState.Paused, $"It is still {status.State}.");
        return status;
    }

    /// <summary>Everything in the level but the ids, as text. Ids are made anew for every object, also by a preview.</summary>
    public string State()
    {
        return string.Join('\n', Level.Objects().Select(entity => string.Join(' ', Level.Registry.GetComponents(entity).Where(record => record.TypeName != "fluint.member")
            .OrderBy(record => record.TypeName, StringComparer.Ordinal).Select(record => $"{record.TypeName} {LevelJson.Serialize(record.Value)}"))).Order(StringComparer.Ordinal));
    }
}
