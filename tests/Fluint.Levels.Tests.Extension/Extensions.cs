//
// Extensions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using System.Text;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Levels.Tests.Extension;

// The example from the documentation of ILevelOperation, word for word.
public sealed record CreatePyramidRequest
{
    [Description("One corner of the base, in metres.")]
    public required Vector3 Min { get; init; }

    [Description("The opposite corner; its height is the tip's height.")]
    public required Vector3 Max { get; init; }

    [Description("The new object's name. Chosen automatically when left out.")]
    public string? Name { get; init; }
}

public sealed class CreatePyramid : LevelOperation<CreatePyramidRequest>
{
    public override string Name => "create_pyramid";
    public override string Description => "Creates a four-sided pyramid that fills a box.";

    protected override void Execute(CreatePyramidRequest request, IEditContext context)
    {
        var box = LevelBounds.FromCorners(context.Snap(request.Min), context.Snap(request.Max));
        if (box.Size.Y <= 0)
        {
            throw new LevelEditException("invalid_size", "The pyramid has no height.",
                "Make max.y larger than min.y.");
        }

        var builder = new SolidBuilder();
        var a = builder.AddVertex(new Vector3(box.Min.X, box.Min.Y, box.Max.Z));
        var b = builder.AddVertex(new Vector3(box.Max.X, box.Min.Y, box.Max.Z));
        var c = builder.AddVertex(new Vector3(box.Max.X, box.Min.Y, box.Min.Z));
        var d = builder.AddVertex(new Vector3(box.Min.X, box.Min.Y, box.Min.Z));
        var tip = builder.AddVertex(new Vector3(box.Center.X, box.Max.Y, box.Center.Z));
        builder.AddFace(d, c, b, a); // corners counter-clockwise, seen from outside
        builder.AddFace(a, b, tip);
        builder.AddFace(b, c, tip);
        builder.AddFace(c, d, tip);
        builder.AddFace(d, a, tip);
        context.CreateSolid(request.Name, "pyramid", builder.Build());
    }
}

public sealed class NameListExporter : ILevelExporter
{
    public LevelExportFormat Format => new("names", "A list of the objects' names.");

    public LevelExportResult Export(ExportScene scene, LevelExportOptions options)
    {
        return new LevelExportResult([
            new LevelExportFile(options.Name + ".txt", Encoding.UTF8.GetBytes(string.Join('\n', scene.Nodes.Select(node => node.Name))))
        ], []);
    }
}

/// <summary>A rule of a game: no object may keep the name it was given automatically.</summary>
public sealed class NamingRule : ILevelRule
{
    public string Name => "naming";

    public string Description => "Objects called box. Not noticed: other lazy names.";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        return context.Solids.Where(solid => solid.Name == "box").Select(solid => new LevelFinding("Think of a better name.", [solid.Name], null));
    }
}

public sealed class BrokenRule : ILevelRule
{
    public string Name => "broken";

    public string Description => "Always fails. Not noticed: anything.";

    public IReadOnlyList<LevelRuleSetting> Settings => [];

    public IEnumerable<LevelFinding> Check(LevelRuleContext context)
    {
        throw new System.InvalidOperationException("This rule has a mistake.");
    }
}

/// <summary>What a module has to bring so that S works in Edit mode.</summary>
public sealed record ScaleElementsRequest
{
    public required string Object { get; init; }

    public IReadOnlyList<int> Vertices { get; init; } = [];

    public IReadOnlyList<SolidEdge> Edges { get; init; } = [];

    public FaceSelector? Faces { get; init; }

    public required Vector3 Factor { get; init; }

    public required Vector3 Pivot { get; init; }
}

public sealed class ScaleElements : LevelOperation<ScaleElementsRequest>
{
    public override string Name => "scale_elements";

    public override string Description => "Scales corners, edges or faces of one solid.";

    protected override void Execute(ScaleElementsRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        if (!context.Document.TryGetSolid(entity, out var solid))
        {
            throw new LevelEditException("not_solid", "This is not a solid.");
        }

        var corners = request.Vertices.Concat(request.Edges.SelectMany(edge => new[] { edge.A, edge.B }))
            .Concat(request.Faces == null ? [] : context.FindFaces(entity, request.Faces).SelectMany(face => solid.Face(face).Vertices)).ToHashSet();
        var pose = context.Document.PoseOf(entity);
        context.Set(entity, new SolidShape(solid.WithPositions(corner => !corners.Contains(corner.Id) ? corner.Position
            : pose.ToLocal(request.Pivot + (pose.ToWorld(corner.Position).ToVector3() - request.Pivot) * request.Factor).ToVector3())));
    }
}

/// <summary>A part that a module adds to materials. Nothing in the product burns yet.</summary>
[MaterialPart("fire", "How it behaves in a fire.")]
public record struct Burnable(
    [Value("How well it burns.", Min = 0, Max = 1, Step = 0.01)] float Burns = 0,
    [Value("How long it burns.", Min = 1, Unit = "s")] int Seconds = 3);

/// <summary>What a module does with its part: it asks for it, and a material without it does not burn.</summary>
public sealed class Fire(IMaterials materials) : ILevelExporter
{
    public LevelExportFormat Format => new("fire", "What burns, for the tests.");

    public LevelExportResult Export(ExportScene scene, LevelExportOptions options)
    {
        var lines = scene.Materials.Where(name => materials.Find(name)?.TryGet(out Burnable _) == true)
            .Select(name => materials.Find(name)!.TryGet(out Burnable fire) ? FormattableString.Invariant($"{name} {fire.Burns} {fire.Seconds}") : "");
        return new LevelExportResult([new LevelExportFile("fire.txt", Encoding.UTF8.GetBytes(string.Join('\n', lines)))], []);
    }
}
