//
// DimensionOperations.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring;

/// <summary>Measures something and keeps the measure in the level.</summary>
public sealed record CreateDimensionRequest
{
    [Description("Where it begins: a corner, an edge, a face or a point, for example {\"object\": \"wall-1\", \"edge\": [0, 1]}. An edge alone is measured from end to end, and one of something round gives the diameter, or the radius of an arc.")]
    public required MeasuredPlace From
    {
        get;
        init;
    }

    [Description("Where it ends. To an edge or a face the distance is measured at right angles; between two that are not parallel it is the angle.")]
    public MeasuredPlace? To
    {
        get;
        init;
    }

    [Description("Which part counts: straight for all of it, x, y or z for the distance along one axis only, top, front or side for the distance or angle as seen from there.")]
    public DimensionWay Way
    {
        get;
        init;
    }

    [Description("Where its line is, in metres in the world: from the middle between both ends, from the tip of an angle or from the centre of a circle to the line. Beside the thing when left out.")]
    public Vector3? Aside
    {
        get;
        init;
    }

    [Description("The dimension's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }
}

public sealed class CreateDimension(IDimensions? dimensions = null) : LevelOperation<CreateDimensionRequest>
{
    public override string Name => "create_dimension";

    public override string Description =>
        "Puts a dimension into the level: a distance, an angle or a diameter that stays and follows the corners, edges and faces it holds on to. It is never in finished pictures or exports. level-measure reads all of them, and also measures without keeping anything.";

    protected override void Execute(CreateDimensionRequest request, IEditContext context)
    {
        var dimension = MeasuredParts.Need(dimensions).Make(context.Document, context.Find, request.From, request.To, request.Way, request.Aside);
        var entity = context.Create(request.Name, dimension.Kind switch { DimensionKind.Angle => "angle", DimensionKind.Circle => "round", _ => "length" });
        context.Set(entity, dimension);
    }
}

/// <summary>Changes a dimension. What is left out stays as it is.</summary>
public sealed record SetDimensionRequest
{
    [Description("Name or id of the dimension; \"@selection\" for the selected one.")]
    public required string Dimension
    {
        get;
        init;
    }

    [Description("Something else to begin at, also when what was there is gone.")]
    public MeasuredPlace? From
    {
        get;
        init;
    }

    [Description("Something else to end at.")]
    public MeasuredPlace? To
    {
        get;
        init;
    }

    [Description("Which part counts: straight, x, y, z, top, front or side.")]
    public DimensionWay? Way
    {
        get;
        init;
    }

    [Description("Where its line is, in metres in the world: from the middle between both ends, from the tip of an angle or from the centre of a circle to the line.")]
    public Vector3? Aside
    {
        get;
        init;
    }
}

public sealed class SetDimension(IDimensions? dimensions = null) : LevelOperation<SetDimensionRequest>
{
    public override string Name => "set_dimension";

    public override string Description => "Changes a dimension: what it holds on to, which part of the distance counts, or where its line is. It never moves what it measures.";

    protected override void Execute(SetDimensionRequest request, IEditContext context)
    {
        var entity = context.FindDimension(request.Dimension);
        context.Document.Registry.TryGet<Dimension>(entity, out var before);
        context.Set(entity, MeasuredParts.Need(dimensions).Change(context.Document, context.Find, before, request.From, request.To, request.Way, request.Aside));
    }
}
