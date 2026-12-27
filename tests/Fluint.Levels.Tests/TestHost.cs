//
// TestHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Concurrent;
using Fluint.Graphics.API.Common;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels;
using Fluint.Layer.Runtime;
using Fluint.Layer.VirtualFileSystem;
using Fluint.Storage;
using Xunit;

namespace Fluint.Levels.Tests;

/// <summary>
///     The level core as the program sees it: found by scanning a folder of DLLs and reached through contracts only.
/// </summary>
internal sealed class TestHost : IDisposable
{
    private static readonly ConcurrentDictionary<string, ModuleManifest> Manifests = new();

    public TestHost(string folder = "base", LevelWorkspace? workspace = null, ModuleStore? modules = null, Action<ModuleCollection>? more = null)
    {
        Workspace = workspace ?? new LevelWorkspace(Path.Combine(AppContext.BaseDirectory, "projects"));
        Modules = LoadedOnce.LoadManifest(ManifestOf(folder), configure: services =>
        {
            services.AddInstance<ILevelFileStore>(new LevelFileStore());
            services.AddInstance(Workspace);
            services.AddInstance<IImageReader>(new ImageReader());
            if (modules != null)
            {
                services.AddInstance(modules);
            }

            more?.Invoke(services);
        });
        Packet = Modules.GenerateModulePacket(null);
    }

    public LevelWorkspace Workspace { get; }

    public ModuleCollection Modules { get; }

    public ModulePacket Packet { get; }

    public ILevelEditor Editor => Packet.GetSingleton<ILevelEditor>();

    public ILevelQueries Queries => Packet.GetSingleton<ILevelQueries>();

    public ILevelDocuments Documents => Packet.GetSingleton<ILevelDocuments>();

    public IVirtualFileSystem Project => Packet.GetSingleton<IVirtualFileSystem>();

    public ILevelExport Export => Packet.GetSingleton<ILevelExport>();

    public ILevelViewRenderer Renderer => Packet.GetSingleton<ILevelViewRenderer>();

    public void Dispose()
    {
        Packet.Dispose();
    }

    public static ModuleManifest ManifestOf(string folder)
    {
        return Manifests.GetOrAdd(folder, name => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, name)));
    }
}

/// <summary>A document with one agent's session, and short ways to use it.</summary>
internal sealed class Level : IDisposable
{
    public Level(TestHost? host = null, LevelDocument? document = null, LevelUserKind kind = LevelUserKind.Agent)
    {
        Host = host ?? new TestHost();
        Document = document ?? Host.Documents.Create();
        Session = Document.OpenSession("tester", kind);
    }

    public TestHost Host { get; }

    public LevelDocument Document { get; }

    public LevelSession Session { get; }

    public void Dispose()
    {
        Host.Dispose();
    }

    /// <summary>Runs operations and fails the test when they fail.</summary>
    public EditResult Do(string json, LevelSession? session = null)
    {
        var result = Host.Editor.ExecuteJson(session ?? Session, json);
        Assert.True(result.Ok, $"{result.Error?.Message} {result.Error?.Hint} (step {result.FailedStep})");
        return result;
    }

    public LevelError Fail(string json)
    {
        var before = LevelJson.Serialize(Host.Queries.Describe(Document, true));
        var revision = Document.Registry.TakeSnapshot();
        var result = Host.Editor.ExecuteJson(Session, json);
        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.NotNull(revision);
        Assert.Equal(before, LevelJson.Serialize(Host.Queries.Describe(Document, true)));
        return result.Error;
    }

    public LevelObjectInfo Info(string name)
    {
        return Host.Queries.Describe(Document, Assert.Single(Document.FindByName(name)), true);
    }

    public Fluint.Layer.Levels.Geometry.Solid Solid(string name)
    {
        Assert.True(Document.TryGetSolid(Assert.Single(Document.FindByName(name)), out var solid));
        return solid;
    }

    public SolidReport Check(string name)
    {
        return Host.Queries.Validate(Solid(name));
    }

    /// <summary>Everything in the document as text, to compare states exactly.</summary>
    public string State()
    {
        return State(Document);
    }

    public static string State(LevelDocument document)
    {
        return string.Join('\n', document.Objects().SelectMany(entity => document.Registry.GetComponents(entity))
            .Select(record => $"{record.EntityId} {record.TypeName} {LevelJson.Serialize(record.Value)}").Order(StringComparer.Ordinal));
    }
}
