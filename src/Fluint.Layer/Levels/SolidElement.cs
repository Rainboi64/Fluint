//
// SolidElement.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Levels;

/// <summary>What is picked in Edit mode.</summary>
public enum ElementKind
{
    Corners,
    Edges,
    Faces
}

/// <summary>A corner, an edge or a face of a solid, by its ids.</summary>
/// <param name="Kind">Which of the three.</param>
/// <param name="A">The id of the corner or face, or the smaller corner id of the edge.</param>
/// <param name="B">The other corner of the edge, otherwise 0.</param>
public readonly record struct SolidElement(ElementKind Kind, int A, int B = 0) : IComparable<SolidElement>
{
    public SolidEdge Edge => new(A, B);

    public static SolidElement Corner(int id)
    {
        return new SolidElement(ElementKind.Corners, id);
    }

    public static SolidElement Of(SolidEdge edge)
    {
        return new SolidElement(ElementKind.Edges, edge.A, edge.B);
    }

    public static SolidElement Face(int id)
    {
        return new SolidElement(ElementKind.Faces, id);
    }

    public int CompareTo(SolidElement other)
    {
        return (Kind, A, B).CompareTo((other.Kind, other.A, other.B));
    }

    /// <summary>As commands write it: <c>4</c>, or <c>0-1</c> for an edge.</summary>
    public override string ToString()
    {
        return Kind == ElementKind.Edges ? Edge.ToString() : A.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The ids of the corners it consists of.</summary>
    public IEnumerable<int> CornersIn(Solid solid)
    {
        return Kind switch
        {
            ElementKind.Corners => [A],
            ElementKind.Edges => [A, B],
            _ => solid.Face(A).Vertices.Distinct()
        };
    }
}

/// <summary>
///     Edit mode as data: which block a user works inside of and what is picked in it, all in their
///     <see cref="LevelSelection" />. The editor, the panels and the commands use these, so that they agree.
/// </summary>
public static class SolidElements
{
    /// <summary>Every corner, edge or face there is.</summary>
    public static IEnumerable<SolidElement> Of(Solid solid, ElementKind kind)
    {
        return kind switch
        {
            ElementKind.Corners => solid.Vertices.Select(vertex => SolidElement.Corner(vertex.Id)),
            ElementKind.Edges => solid.Topology.Edges.Select(SolidElement.Of),
            _ => solid.Faces.Select(face => SolidElement.Face(face.Id))
        };
    }

    /// <summary>The selection for Edit mode in the one block among <paramref name="objects" />, with nothing picked yet.</summary>
    /// <exception cref="LevelEditException">There is none, there are several, or it is not a visible block.</exception>
    public static LevelSelection Enter(LevelDocument document, IEnumerable<StableId> objects, ElementKind kind)
    {
        var found = new List<(StableId Id, Entity Entity)>();
        foreach (var id in objects)
        {
            if (document.Registry.TryGetEntity(id, out var entity))
            {
                found.Add((id, entity));
            }
        }

        switch (found.Count)
        {
            case 0:
                throw new LevelEditException("edit_nothing", "Select a block to edit first.");
            case > 1:
                throw new LevelEditException("edit_several", "Edit mode works on one block. Select only one.");
        }

        var (block, only) = found[0];
        if (!document.Registry.Has<SolidShape>(only))
        {
            throw document.KindOf(only) switch
            {
                LevelObjectKind.Group => new LevelEditException("edit_group", "This is a group, and Edit mode works on one block. Select one of its parts."),
                LevelObjectKind.Repeat => new LevelEditException("edit_repeat", "This is a repeat, and Edit mode works on one block. Double click it and choose a block of the first; the others follow."),
                LevelObjectKind.Copy => new LevelEditException("edit_copy", "This is a copy of a prefab. Open the prefab to change all copies, or detach this one to edit its blocks."),
                LevelObjectKind.Living or LevelObjectKind.Piece => new LevelEditException("edit_living", "This has grown from a script. Make plain blocks of it to edit them, or change one piece in Details."),
                _ => new LevelEditException("edit_no_block", "This is not a block, so it has no corners to edit.")
            };
        }

        return document.IsHidden(only)
            ? throw new LevelEditException("edit_hidden", "This block is hidden. Show it first.")
            : LevelSelection.Of(block) with { Editing = kind };
    }

    /// <summary>The block a selection is inside of. False when it is not in Edit mode, or when the block is gone.</summary>
    public static bool TryGetEdited(this LevelDocument document, LevelSelection selection, out Entity entity, out Solid solid)
    {
        if (selection is { Editing: not null, Objects: [var id] } && document.Registry.TryGetEntity(id, out entity)
                                                                 && document.Registry.TryGet<SolidShape>(entity, out var shape))
        {
            solid = shape.Solid;
            return true;
        }

        (entity, solid) = (default, null!);
        return false;
    }

    /// <summary>The same Edit mode with exactly these picked. Those of another kind are left out.</summary>
    public static LevelSelection Picking(this LevelSelection selection, IEnumerable<SolidElement> elements)
    {
        var kind = selection.Editing;
        var picked = elements.Where(element => element.Kind == kind).Distinct().Order().ToList();
        return selection with
        {
            Vertices = kind == ElementKind.Corners ? [.. picked.Select(element => element.A)] : [],
            Edges = kind == ElementKind.Edges ? [.. picked.Select(element => element.Edge)] : [],
            Faces = kind == ElementKind.Faces ? [.. picked.Select(element => element.A)] : []
        };
    }

    /// <summary>
    ///     The same place picked as another kind: a face becomes its edges or corners, and corners become the edges and faces
    ///     that they make up completely.
    /// </summary>
    public static LevelSelection As(this LevelSelection selection, ElementKind kind, Solid solid)
    {
        if (selection.Editing == kind)
        {
            return selection;
        }

        var picked = selection.Picked.ToHashSet();
        var corners = picked.SelectMany(element => element.CornersIn(solid)).ToHashSet();
        var next = selection with { Editing = kind };
        return (selection.Editing, kind) switch
        {
            // Through the corners, picking the top and the bottom would also pick what is between them.
            (ElementKind.Faces, ElementKind.Edges) => next.Picking(selection.Faces.SelectMany(face => EdgesAround(solid, face)).Select(SolidElement.Of)),
            (ElementKind.Edges, ElementKind.Faces) => next.Picking(solid.Faces.Where(face =>
                EdgesAround(solid, face.Id).All(edge => picked.Contains(SolidElement.Of(edge)))).Select(face => SolidElement.Face(face.Id))),
            _ => next.Picking(Of(solid, kind).Where(element => element.CornersIn(solid).All(corners.Contains)))
        };
    }

    /// <summary>Without what the solid no longer has. The same object when nothing is missing.</summary>
    public static LevelSelection Existing(this LevelSelection selection, Solid solid)
    {
        var edges = selection.Edges.IsEmpty ? null : solid.Topology.Edges.ToHashSet();
        return selection.Vertices.All(solid.HasVertex) && selection.Faces.All(id => solid.TryGetFace(id, out _)) && selection.Edges.All(edge => edges!.Contains(edge))
            ? selection
            : selection.Picking(selection.Picked.Where(Of(solid, selection.Editing ?? default).ToHashSet().Contains));
    }

    /// <summary>The edges around some faces, those of holes too, each once.</summary>
    public static IEnumerable<SolidEdge> EdgesAround(Solid solid, IEnumerable<int> faces)
    {
        return faces.SelectMany(face => EdgesAround(solid, face)).Distinct();
    }

    // Without the bridges to holes, which are no edges.
    private static IEnumerable<SolidEdge> EdgesAround(Solid solid, int face)
    {
        return solid.Loops(solid.Face(face)).SelectMany(loop => loop.Select((corner, i) => new SolidEdge(corner, loop[(i + 1) % loop.Length])));
    }
}
