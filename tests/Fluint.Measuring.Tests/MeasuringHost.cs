//
// MeasuringHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.Runtime;
using Fluint.Storage;
using Xunit;

namespace Fluint.Measuring.Tests;

/// <summary>Measuring as the program sees it: found by scanning a folder of DLLs and reached through contracts only.</summary>
internal sealed class MeasuringHost : IDisposable
{
    private static readonly Lazy<ModuleManifest> Manifest = new(() => ModulesManager.GenerateManifest(Path.Combine(AppContext.BaseDirectory, "base")));
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-measuring-").FullName;

    public MeasuringHost()
    {
        Workspace = new LevelWorkspace(_folder);
        Packet = LoadedOnce.LoadManifest(Manifest.Value, collection =>
        {
            collection.AddInstance<ILevelFileStore>(new LevelFileStore());
            collection.AddInstance(Workspace);
        }).GenerateModulePacket(null);
        Level = Packet.GetSingleton<ILevelDocuments>().Create();
        Workspace.Documents.Add(Level);
        Workspace.Current = Level;
        Session = Level.OpenSession("tester", LevelUserKind.Agent);
        Session.Grid = Session.Grid with { Snap = false };
    }

    public LevelWorkspace Workspace { get; }

    public ModulePacket Packet { get; }

    public LevelDocument Level { get; }

    public LevelSession Session { get; }

    public ILevelEditor Editor => Packet.GetSingleton<ILevelEditor>();

    public IDimensions Dimensions => Packet.GetSingleton<IDimensions>();

    public void Dispose()
    {
        Packet.Dispose();
        Directory.Delete(_folder, true);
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

    /// <summary>A block of 2 x 1 x 3 metres in a corner of the level.</summary>
    public void Box(string name = "box")
    {
        Do($$"""{"op": "create_box", "name": "{{name}}", "min": [0, 0, 0], "max": [2, 1, 3]}""");
    }

    public Entity Find(string name)
    {
        return Assert.Single(Level.FindByName(name));
    }

    /// <summary>The id of the corner of a block that is at a point of the world.</summary>
    public int Corner(string name, double x, double y, double z)
    {
        var entity = Find(name);
        Assert.True(Level.TryGetSolid(entity, out var solid));
        var pose = Level.PoseOf(entity);
        return Assert.Single(solid.Vertices, vertex => (pose.ToWorld((Double3)vertex.Position) - new Double3(x, y, z)).Length < 1e-4).Id;
    }

    /// <summary>An edge as it is written in an operation.</summary>
    public string Edge(string name, (double X, double Y, double Z) from, (double X, double Y, double Z) to)
    {
        return $"[{Corner(name, from.X, from.Y, from.Z)}, {Corner(name, to.X, to.Y, to.Z)}]";
    }

    /// <summary>The id of the face of a block that looks in a direction.</summary>
    public int Face(string name, double x, double y, double z)
    {
        var entity = Find(name);
        Assert.True(Level.TryGetSolid(entity, out var solid));
        var pose = Level.PoseOf(entity);
        return Assert.Single(solid.Faces, face => (pose.DirectionToWorld(solid.Normal(face)) - new Double3(x, y, z)).Length < 1e-4).Id;
    }

    /// <summary>Makes a dimension from a request without its operation and name, and says what it shows.</summary>
    public DimensionReading Measure(string request, string name = "measure")
    {
        Do($$"""{"op": "create_dimension", "name": "{{name}}", {{request[1..]}}""");
        return Read(name);
    }

    public Dimension Dimension(string name = "measure")
    {
        Assert.True(Level.Registry.TryGet<Dimension>(Find(name), out var dimension));
        return dimension;
    }

    /// <summary>What the command level-measure says about the level.</summary>
    public string List()
    {
        var command = Packet.GetInstances<ICommand>().Single(item => item.Descriptor.Name == "level-measure");
        return command.Run(CommandBinder.FromTokens(command.Descriptor, [])).Message;
    }

    public DimensionReading Read(string name = "measure")
    {
        return Dimensions.Read(Level, Dimension(name));
    }
}
