//
// GuideOperations.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring;

/// <summary>Makes a line or a plane to snap to.</summary>
public sealed record CreateGuideRequest
{
    [Description("Name or id of what the guide begins at: a block, of which edge or face says more, or another guide.")]
    public string? Object
    {
        get;
        init;
    }

    [Description("An edge of the block, for example [0, 1]: the guide is a line in line with it. One of something round gives the axis through its centre.")]
    public SolidEdge? Edge
    {
        get;
        init;
    }

    [Description("The id of a face of the block: the guide is the plane that the face is in.")]
    public int? Face
    {
        get;
        init;
    }

    [Description("Without object: a point on the guide.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("Without object: the direction of a line.")]
    public Vector3? Along
    {
        get;
        init;
    }

    [Description("Without object: the direction that a plane looks in.")]
    public Vector3? Facing
    {
        get;
        init;
    }

    [Description("How far away from there the guide is, in metres. For a plane that is the way it looks, and for a line the way towards says.")]
    public float By
    {
        get;
        init;
    }

    [Description("For a line with by: the direction to move it in. Only what is at right angles to the line counts.")]
    public Vector3? Towards
    {
        get;
        init;
    }

    [Description("The guide's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }
}

public sealed class CreateGuide(IDimensions? dimensions = null) : LevelOperation<CreateGuideRequest>
{
    public override string Name => "create_guide";

    public override string Description =>
        "Makes a guide: a line or a plane without end that the mouse snaps to. It begins at an edge, a face or another guide, or at a point, and lies a distance away from there. Guides are saved with the level and are never in finished pictures or exports. translate and rotate move them, delete_guides removes all of them.";

    protected override void Execute(CreateGuideRequest request, IEditContext context)
    {
        var (at, way, isPlane) = Find(request, context);
        var by = Double3.Zero;
        if (isPlane)
        {
            by = way * request.By;
        }
        else if (request.By != 0)
        {
            var towards = (Double3)(request.Towards ?? throw new LevelEditException("missing_parameter", "A line can be moved in many directions, so by needs towards too.", "For example [0, 1, 0] for up."));
            towards = (towards - way * Double3.Dot(towards, way)).Normalized();
            by = towards == Double3.Zero ? throw new LevelEditException("no_direction", "towards goes along the line, so the line would stay where it is.", "Choose a direction at right angles to it.") : towards * request.By;
        }

        var guide = context.Create(request.Name, isPlane ? "plane" : "guide");
        context.Set(guide, new Guide(isPlane));
        context.Set(guide, MeasuredParts.On(at + by, way));
    }

    private (Double3 At, Double3 Way, bool IsPlane) Find(CreateGuideRequest request, IEditContext context)
    {
        if (request.Object == null)
        {
            if (request.Edge != null || request.Face != null)
            {
                throw new LevelEditException("missing_parameter", "An edge or a face needs object too: the block it is on.");
            }

            var point = request.At ?? throw new LevelEditException("missing_parameter", "A guide needs object, or at with along or facing.", "For example {\"at\": [0, 0, 0], \"along\": [1, 0, 0]}.");
            return request switch
            {
                { Along: { } line, Facing: null } => (point, MeasuredParts.Direction(line, "along"), false),
                { Along: null, Facing: { } plane } => (point, MeasuredParts.Direction(plane, "facing"), true),
                _ => throw new LevelEditException("missing_parameter", "A guide needs along for a line or facing for a plane, and not both.")
            };
        }

        var entity = context.Find(request.Object);
        if (request.Edge == null && request.Face == null && !context.Document.Registry.Has<Guide>(entity))
        {
            throw new LevelEditException("missing_parameter", $"It is not clear what of {context.Document.NameOf(entity)} is meant.", "Say edge or face. level-describe with geometry lists the ids.");
        }

        // Where these are is known by the dimensions already. The guide itself does not follow the block afterwards.
        var measuring = MeasuredParts.Need(dimensions);
        var place = new MeasuredPlace { Object = request.Object, Edge = request.Edge, Face = request.Face };
        var (from, way, kind) = measuring.LineOf(context.Document, context.Find, place);
        return (from, way, kind);
    }
}

/// <summary>Puts a guide somewhere else.</summary>
public sealed record SetGuideRequest
{
    [Description("Name or id of the guide; \"@selection\" for the selected one.")]
    public required string Guide
    {
        get;
        init;
    }

    [Description("Another point on it.")]
    public Vector3? At
    {
        get;
        init;
    }

    [Description("Another direction: of a line, or that a plane looks in.")]
    public Vector3? Along
    {
        get;
        init;
    }
}

public sealed class SetGuide : LevelOperation<SetGuideRequest>
{
    public override string Name => "set_guide";

    public override string Description => "Puts a guide somewhere else or turns it. What was made with its help stays where it is.";

    protected override void Execute(SetGuideRequest request, IEditContext context)
    {
        var entity = context.FindGuide(request.Guide);
        var pose = context.Document.PoseOf(entity);
        var at = request.At ?? pose.Position;
        context.Set(entity, request.Along is { } along ? MeasuredParts.On(at, MeasuredParts.Direction(along, "along")) : pose with { Position = at });
    }
}

/// <summary>Deletes all guides.</summary>
public sealed record DeleteGuidesRequest;

public sealed class DeleteGuides : LevelOperation<DeleteGuidesRequest>
{
    public override string Name => "delete_guides";

    public override string Description => "Deletes all guides of the level. delete removes single ones.";

    protected override void Execute(DeleteGuidesRequest request, IEditContext context)
    {
        var guides = context.Document.Objects().Where(context.Document.Registry.Has<Guide>).ToList();
        if (guides.Count == 0)
        {
            throw new LevelEditException("no_guides", "There are no guides in this level.");
        }

        foreach (var guide in guides)
        {
            context.Delete(guide);
        }
    }
}
