//
// Pointed.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.UI;

namespace Fluint.Measuring.Editor;

internal enum PointedKind
{
    Point,
    Line,
    Face
}

/// <summary>What the mouse is over, in the words of the operations.</summary>
/// <param name="Kind">Whether it is a point, a line or a face.</param>
/// <param name="Place">What the operations call it.</param>
/// <param name="At">Where, in the world.</param>
internal sealed record Pointed(PointedKind Kind, MeasuredPlace Place, Vector3 At)
{
    /// <summary>The object it is on, or <see cref="StableId.None" />.</summary>
    public StableId Object
    {
        get;
        init;
    }

    /// <summary>Along a line, or away from a face or the plane of a circle. Zero for any other point.</summary>
    public Vector3 Direction
    {
        get;
        init;
    }

    /// <summary>The ends of the line.</summary>
    public (Vector3 From, Vector3 To)? Line
    {
        get;
        init;
    }

    /// <summary>For a point: the centre of a circle or an arc.</summary>
    public bool IsRound
    {
        get;
        init;
    }

    public bool IsGuide
    {
        get;
        init;
    }

    /// <summary>For the middle of an edge: the edge, which is what one means who then clicks beside it.</summary>
    public MeasuredPlace? Edge
    {
        get;
        init;
    }

    /// <summary>For the centre of a face: the face, which is what one means who drags something away from it. Otherwise the same.</summary>
    public Pointed OrFace()
    {
        return Kind != PointedKind.Point || IsRound || Direction == Vector3.Zero ? this
            : new Pointed(PointedKind.Face, FaceId is { } face ? Place with { Face = face } : Place with { Facing = Direction }, At) { Object = Object, Direction = Direction };
    }

    /// <summary>For the centre of a face of a block: which one.</summary>
    public int? FaceId
    {
        get;
        init;
    }

    /// <summary>What can be measured without anything else: an edge or something round.</summary>
    public MeasuredPlace? Alone => Kind == PointedKind.Line && !IsGuide && Place.Edge != null ? Place : Edge;

    /// <summary>Whether both mean the same place.</summary>
    public bool IsSame(Pointed other)
    {
        return Kind == other.Kind && Object == other.Object && (Kind == PointedKind.Point ? Vector3.Distance(At, other.At) < 1e-3f : Place with { At = null } == other.Place with { At = null });
    }

    /// <summary>What there is at a point of the view, or null. It also tells the editor what is caught, so that it is marked.</summary>
    /// <param name="context">The editor.</param>
    /// <param name="pointer">In the view.</param>
    /// <param name="faces">Whether faces count too, which are nearly everywhere in 3D.</param>
    public static Pointed? Under(IMapContext context, Vector2 pointer, bool faces)
    {
        if (context.Catch(pointer, new CatchOptions { Always = true }) is { } caught)
        {
            context.Caught = caught;
            context.Hovered = caught.Id;
            return Of(caught);
        }

        if (!faces || context.View.IsFlat || context.PickSurface(pointer) is not { Id.IsNone: false } hit || hit.Direction == Vector3.Zero)
        {
            return null;
        }

        context.Hovered = hit.Id;
        var place = new MeasuredPlace { Object = hit.Id.ToString(), At = hit.Point };
        return new Pointed(PointedKind.Face, hit.Face is { } face ? place with { Face = face } : place with { Facing = hit.Direction }, hit.Point) { Object = hit.Id, Direction = hit.Direction };
    }

    private static Pointed Of(in MapCatch caught)
    {
        var place = new MeasuredPlace { Object = caught.Id.IsNone ? null : caught.Id.ToString(), At = caught.Point };
        var edge = caught.Element is { Kind: ElementKind.Edges } side ? side.Edge : (SolidEdge?)null;
        if (caught.IsPoint || caught.Line is not var (from, to))
        {
            return new Pointed(PointedKind.Point, place, caught.Point)
            {
                Object = caught.Id, Direction = caught.Direction, FaceId = caught.Element is { Kind: ElementKind.Faces } whole ? whole.A : null, IsRound = caught.Radius > 0 && caught.Direction != Vector3.Zero, Edge = caught.Kind == CatchKind.Middle && edge is { } half ? place with { Edge = half } : null
            };
        }

        var isGuide = caught.Kind == CatchKind.Guide;
        var way = Vector3.Normalize(to - from);
        return new Pointed(PointedKind.Line, isGuide ? place : edge is { } known ? place with { Edge = known } : place with { Along = way }, caught.Point)
        {
            Object = caught.Id, Direction = way, Line = (from, to), IsGuide = isGuide
        };
    }

    /// <summary>Shows what it is.</summary>
    public void Draw(IMapContext context, IMapPainter painter, ThemeColor color)
    {
        if (Kind == PointedKind.Line && Line is var (from, to))
        {
            if (IsGuide && Lines.InView(painter.View, from, Direction) is var (start, end))
            {
                painter.Line(start, end, color, 2);
            }
            else if (!IsGuide)
            {
                painter.Line(from, to, color, 2.6f);
            }
        }
        else if (Kind == PointedKind.Face)
        {
            foreach (var (one, other) in Outline(context.Document))
            {
                painter.Line(one, other, color, 2);
            }
        }
        else if (Kind == PointedKind.Point && painter.View.TryToScreen(At, out var at))
        {
            painter.Handle(at, color, false, true);
        }
    }

    private IEnumerable<(Vector3 From, Vector3 To)> Outline(LevelDocument document)
    {
        if (Place.Face is not { } id || !document.Registry.TryGetEntity(Object, out var entity) || !document.TryGetSolid(entity, out var solid) || !solid.TryGetFace(id, out var face))
        {
            yield break;
        }

        var pose = document.PoseOf(entity);
        for (var i = 0; i < face.Vertices.Length; i++)
        {
            yield return (pose.ToWorld((Double3)solid.Position(face.Vertices[i])).ToVector3(), pose.ToWorld((Double3)solid.Position(face.Vertices[(i + 1) % face.Vertices.Length])).ToVector3());
        }
    }

    /// <summary>For <see cref="IDimensions" />: the places here name objects by their id.</summary>
    public static Entity Find(LevelDocument document, string id)
    {
        return StableId.TryParse(id, out var known) && document.Registry.TryGetEntity(known, out var entity) ? entity
            : throw new LevelEditException("object_not_found", "What was measured is gone.");
    }
}
