//
// RepeatHolesTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>In Edit mode: shows a hole of the block several times. It feels like <see cref="RepeatTool" />, but the block is really cut.</summary>
/// <remarks>
///     The mouse is in the plane that the hole begins in, and in a turned block it goes along the sides of that block. The new holes do not
///     follow the first. But as long as nothing else was done, <see cref="Newest" /> has their numbers, and they can be made again with others.
/// </remarks>
public sealed class RepeatHolesTool(ILocalizationManager? texts = null) : RepeatTool(texts)
{
    public const string HolesId = "repeat_holes";

    private readonly ILocalizationManager? _texts = texts;

    private (Solid Solid, int Face, SolidHole? Hole)? _known;
    private Pose _space = Pose.Identity;
    private LevelBounds _world;

    public override string Id => HolesId;

    public override string Title => _texts.Text("tool.repeat_holes", "Repeat a hole");

    public override bool IsForElements => true;

    protected override string Operation => HolesId;

    protected override RepeatChoice Usual => new() { Kind = RepeatKind.Around };

    protected override string ChooseHint => _texts.Text("repeat.hole.hint", "Click a wall of the hole that you want to repeat");

    /// <summary>The holes that were made last and what they were made with, or null when something else was done since.</summary>
    internal (LevelUndoStep Step, RepeatHolesRequest Request)? Newest
    {
        get;
        set;
    }

    /// <summary>The hole that a picked face is in, or null.</summary>
    internal static SolidHole? HoleOf(MapController map)
    {
        return map.Tools.OfType<RepeatHolesTool>().FirstOrDefault()?.HoleOf(map, out _);
    }

    // Looking for it goes through all faces around it, and the panels ask in every frame.
    private SolidHole? HoleOf(IMapContext context, out string? problem)
    {
        problem = null;
        if (context.Session.Selection is not { Objects: [var block], Faces: [var face, ..] } || !context.Document.Registry.TryGetEntity(block, out var entity)
            || !context.Document.TryGetSolid(entity, out var solid))
        {
            return null;
        }

        if (_known is not { } known || known.Face != face || !ReferenceEquals(known.Solid, solid))
        {
            _known = known = (solid, face, SolidHole.Of(solid, face, out problem));
        }

        return known.Hole;
    }

    protected override void Leave(IMapContext context)
    {
        context.State.ElementTool = ElementTool.ToolId;
    }

    protected override bool HasChosen(IMapContext context)
    {
        return HoleOf(context, out _) != null;
    }

    protected override void Choose(IMapContext context, InputFrame input)
    {
        if (!input.MouseAvailable || context.PickElements(input.Pointer, ElementKind.Faces) is not [var hit, ..])
        {
            return;
        }

        context.HoveredElements = hit.Elements;
        if (input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            input.ConsumeMouse();
            context.Session.Selection = (context.Session.Selection with { Editing = ElementKind.Faces }).Picking(hit.Elements);
            if (HoleOf(context, out var problem) == null)
            {
                context.Say(problem ?? "", true);
            }
        }
    }

    protected override Source? SourceOf(IMapContext context)
    {
        var document = context.Document;
        if (HoleOf(context, out _) is not { } hole || !document.Registry.TryGetEntity(context.Session.Selection.Objects[0], out var entity))
        {
            return null;
        }

        // The numbers go along the sides of the block. A hole that leans in it has only its own direction.
        var pose = document.PoseOf(entity);
        var up = Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(hole.Looks.ToVector3()[axis]));
        var isStraight = Math.Abs(hole.Looks.ToVector3()[up]) > 0.99999f;
        _space = new Pose(Vector3.Zero, isStraight ? pose.Rotation : Pose.RotationFromAxes(pose.DirectionToWorld(hole.Looks), new Double3(1, 0, 0)));
        Double3[] corners = [.. hole.Outline.Concat(hole.Outline.Select(corner => corner - hole.Looks * hole.Depth)).Select(pose.ToWorld)];
        _world = LevelBounds.Around(corners.Select(corner => corner.ToVector3()))!.Value;
        return new Source(LevelBounds.Around(corners.Select(corner => _space.ToLocal(corner).ToVector3()))!.Value, _space, isStraight ? (LevelAxis)up : LevelAxis.Y,
            document.BoundsOf(entity) is { } box ? _space.ToLocal(box.Center).ToVector3() : null, isStraight);
    }

    protected override EditResult? Make(IMapContext context, RepeatRequest request)
    {
        // Cutting cannot be changed afterwards. So each time the block is whole again first.
        return TakeBack(context) ? context.Execute(Final(context, request)) : null;
    }

    protected override object Final(IMapContext context, RepeatRequest request)
    {
        return new RepeatHolesRequest
        {
            Object = context.Session.Selection.Objects[0].ToString(), Faces = new FaceSelector([context.Session.Selection.Faces[0].ToString(CultureInfo.InvariantCulture)]), Kind = request.Kind,
            Count = request.Kind == RepeatKind.Mirror ? null : request.Count, CountY = request.CountY, CountZ = request.CountZ,
            Step = request.Kind == RepeatKind.Row && request.Step is { } step ? _space.DirectionToWorld(step).ToVector3() : request.Step,
            Angle = request.Angle, At = request.At is { } at ? _space.ToWorld(at).ToVector3() : null, Axis = request.Axis is { } axis ? _space.DirectionToWorld(axis).ToVector3() : null
        };
    }

    protected override void Finished(IMapContext context, EditResult result)
    {
        // Its walls stay picked, so that Details shows its numbers.
        Newest = context.Session.History.Undo.LastOrDefault() is { } step && LastMade is { } made ? (step, (RepeatHolesRequest)Final(context, made)) : null;
    }

    protected override void DrawMarks(IMapPainter painter, RepeatRequest request)
    {
        var numbers = new Repeat(request.Kind, request.Count ?? 1, request.Step ?? Vector3.Zero, request.CountY ?? 1, request.CountZ ?? 1, request.Angle ?? 360);
        var frame = _space with { Position = _world.Center };
        if (request.Axis is { } axis && request.At is { } at)
        {
            frame = new Pose(_space.ToWorld(at).ToVector3(), Pose.RotationFromAxes(_space.DirectionToWorld(axis), new Double3(1, 0, 0)));
        }

        RepeatMarks.Draw(painter, numbers, frame, _world, ThemeColor.Accent);
    }

    protected override bool Fits(string name, RepeatKind kind)
    {
        return name is not ("rise" or "upright") && base.Fits(name, kind);
    }
}
