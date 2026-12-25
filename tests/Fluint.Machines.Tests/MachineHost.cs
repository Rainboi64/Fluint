//
// MachineHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Runtime;
using Fluint.Storage;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>Machines as the program sees them: found by scanning a folder of DLLs and reached through contracts only.</summary>
internal sealed class MachineHost : IDisposable
{
    private static readonly Lazy<ModuleManifest> Manifest = new(() => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")));
    private readonly string _folder;
    private readonly bool _isOwner;

    public MachineHost(MachineHost? before = null, Action<ModuleCollection>? add = null)
    {
        (_folder, _isOwner) = (before?._folder ?? Directory.CreateTempSubdirectory("fluint-machines-").FullName, before == null);
        Workspace = before?.Workspace ?? new LevelWorkspace(_folder);
        // Modules that replace others have to be really new.
        Modules = before == null ? LoadedOnce.LoadManifest(Manifest.Value, Configure) : ModulesManager.LoadManifest(Manifest.Value, configure: Configure);
        Packet = Modules.GenerateModulePacket(null);
        Level = before?.Level ?? Packet.GetSingleton<ILevelDocuments>().Create();
        if (before == null)
        {
            Workspace.Documents.Add(Level);
            Workspace.Current = Level;
        }

        Session = before?.Session ?? Level.OpenSession("tester", LevelUserKind.Agent);
        Session.Grid = Session.Grid with { Snap = false };

        void Configure(ModuleCollection collection)
        {
            collection.AddInstance<ILevelFileStore>(new LevelFileStore());
            collection.AddInstance(Workspace);
            add?.Invoke(collection);
        }
    }

    public LevelWorkspace Workspace { get; }

    public ModuleCollection Modules { get; }

    public ModulePacket Packet { get; }

    public LevelDocument Level { get; }

    public LevelSession Session { get; }

    public LevelMotion Motion => Level.Motion;

    public IMachines Machines => Packet.GetSingleton<IMachines>();

    public ILevelRunner Runner => Packet.GetSingleton<ILevelRunner>();

    public ILooseThings Loose => Packet.GetSingleton<ILooseThings>();

    public ILevelHand Hand => Packet.GetSingleton<ILevelHand>();

    public ILevelEditor Editor => Packet.GetSingleton<ILevelEditor>();

    public static string Engine => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "engine.json"));

    // Cutting all its teeth takes seconds, and nearly every test needs it. So it is built once, and each test gets a copy with the same ids.
    private static readonly Lazy<IReadOnlyList<Change>> Built = new(() =>
    {
        using var host = new MachineHost();
        host.Do(Engine);
        return [.. host.Level.Registry.Entities.ToArray().Select(entity => host.Level.Registry.GetStableId(entity)).Where(id => !id.IsNone)
            .SelectMany(id => host.Level.Registry.TryGetEntity(id, out var entity)
                ? host.Level.Registry.GetComponents(entity).Select(record => Change.ComponentAdded(id, record.TypeName, record.Value)) : [])];
    });

    public static MachineHost WithEngine()
    {
        var host = new MachineHost();
        foreach (var change in Built.Value)
        {
            if (!host.Level.Registry.TryGetEntity(change.EntityId, out _))
            {
                host.Level.Registry.Create(change.EntityId);
            }

            host.Level.Registry.Apply(change);
        }

        return host;
    }

    public void Dispose()
    {
        Packet.Dispose();
        if (_isOwner)
        {
            Directory.Delete(_folder, true);
        }
    }

    public EditResult Do(string json)
    {
        var result = Editor.ExecuteJson(Session, json);
        Assert.True(result.Ok, $"{result.Error?.Message} {result.Error?.Hint} (step {result.FailedStep})");
        return result;
    }

    public LevelError Fail(string json)
    {
        var result = Editor.ExecuteJson(Session, json);
        Assert.False(result.Ok);
        return result.Error!;
    }

    /// <summary>A block of 0.2 m around a point.</summary>
    public void Block(string name, double x, double y, double z = 0)
    {
        Do(FormattableString.Invariant($$"""{"op": "create_box", "name": "{{name}}", "min": [{{x - 0.1}}, {{y - 0.1}}, {{z - 0.1}}], "max": [{{x + 0.1}}, {{y + 0.1}}, {{z + 0.1}}]}"""));
    }

    public void Joint(string kind, string name, string part, string? on, string more)
    {
        Do($$"""{"op": "create_joint", "kind": "{{kind}}", "name": "{{name}}", "part": "{{part}}"{{(on == null ? "" : $", \"on\": \"{on}\"")}}{{(more.Length > 0 ? $", {more}" : "")}}}""");
    }

    public Entity Find(string name)
    {
        return Assert.Single(Level.FindByName(name));
    }

    public StableId Id(string name)
    {
        return Level.IdOf(Find(name));
    }

    /// <summary>What an object moves with.</summary>
    public MotionId Mover(string name)
    {
        var what = Motion.MoverOf(Find(name));
        Assert.NotNull(what);
        return what.Value;
    }

    public double Value(string joint)
    {
        return Machines.Read(Level, Id(joint)).Value!.Value;
    }

    /// <summary>Where an object is shown now.</summary>
    public Pose Shown(string name)
    {
        var entity = Find(name);
        return Motion.PoseOf(entity, Level.PoseOf(entity));
    }

    /// <summary>Where a point of the level is now when it moves with an object.</summary>
    public Vector3 Shown(string name, Vector3 point)
    {
        return Motion.PartOf(Find(name))?.Motion.Moved(point).ToVector3() ?? point;
    }

    public string State()
    {
        return string.Join('\n', Level.Objects().SelectMany(entity => Level.Registry.GetComponents(entity))
            .Select(record => $"{record.EntityId} {record.TypeName} {LevelJson.Serialize(record.Value)}").Order(StringComparer.Ordinal));
    }
}
