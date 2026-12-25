//
// OperationHelpers.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Levels.Operations;

/// <summary>Checks that several operations share.</summary>
internal static class OperationHelpers
{
    /// <summary>The mark that a member gets when its loose group goes away, or null when it has one or could not fall.</summary>
    public static Loose? MarkFor(this LevelDocument document, Entity member, Loose group)
    {
        var kind = document.KindOf(member);
        return document.Registry.Has<Loose>(member) || kind is not (LevelObjectKind.Solid or LevelObjectKind.Copy or LevelObjectKind.Group or LevelObjectKind.Repeat or LevelObjectKind.Living) ? null
            : new Loose(group.Apart && kind is (LevelObjectKind.Group or LevelObjectKind.Repeat));
    }

    /// <summary>Whether everything in a level that has a shape is loose. A copy of it as a prefab is loose too.</summary>
    public static bool IsLoose(this LevelDocument document)
    {
        var any = false;
        foreach (var entity in document.Objects())
        {
            if (document.KindOf(entity) is not (LevelObjectKind.Solid or LevelObjectKind.Copy or LevelObjectKind.Living))
            {
                continue;
            }

            var isLoose = false;
            for (Entity? around = entity; around is { } one && !isLoose; around = document.GroupOf(one))
            {
                isLoose = document.Registry.Has<Loose>(one);
            }

            if (!isLoose)
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    /// <summary>The box between two corners on the user's grid.</summary>
    /// <exception cref="LevelEditException">It is flat.</exception>
    public static LevelBounds SnapBox(this IEditContext context, Vector3 min, Vector3 max)
    {
        var box = LevelBounds.FromCorners(context.Snap(min), context.Snap(max));
        var size = box.Size;
        if (Math.Min(size.X, Math.Min(size.Y, size.Z)) < 0.001f)
        {
            throw new LevelEditException("invalid_size",
                FormattableString.Invariant($"The box is {size.X:0.####} x {size.Y:0.####} x {size.Z:0.####} m, which is flat."),
                "min and max must differ by at least 0.001 on every axis"
                + (context.Session.Grid.Snap ? $"; they are snapped to a grid of {context.Session.Grid.Size} m." : "."));
        }

        return box;
    }

    /// <exception cref="LevelEditException">It is outside the limits.</exception>
    public static void CheckRange(string parameter, int value, int min, int max)
    {
        if (value < min || value > max)
        {
            throw new LevelEditException("out_of_range", $"{parameter} is {value}.", $"Use {min} to {max}.");
        }
    }

    /// <summary>Files an object under a group given by name or id. A group that does not exist yet is created. Null does nothing.</summary>
    public static void PutInGroup(this IEditContext context, Entity entity, string? group)
    {
        if (group == null)
        {
            return;
        }

        var document = context.Document;
        Entity target;
        if (IsNew(document, group))
        {
            target = context.Create(group, "group");
            context.Set(target, new GroupMarker());
            context.Warn($"There was no group called \"{group}\", so it was created.");
        }
        else
        {
            target = context.Find(group);
        }

        if (document.KindOf(target) is not (LevelObjectKind.Group or LevelObjectKind.Repeat))
        {
            throw new LevelEditException("not_a_group", $"{document.NameOf(target)} is not a group.",
                "Create one with the group operation.");
        }

        var seen = new HashSet<Entity>(); // Two users can put groups into each other; do not run in circles.
        for (Entity? outer = target; outer is { } current && seen.Add(current); outer = document.GroupOf(current))
        {
            if (current == entity)
            {
                throw new LevelEditException("group_in_itself",
                    $"{document.NameOf(entity)} cannot be put into {document.NameOf(target)}, because that is inside it.");
            }
        }

        context.Set(entity, new GroupMember(document.IdOf(target)));

        static bool IsNew(LevelDocument document, string group)
        {
            return group.Length > 0 && group[0] != '@' && document.FindByName(group).Count == 0
                   && !(StableId.TryParse(group, out var id) && document.Registry.TryGetEntity(id, out _));
        }
    }

    /// <summary>The objects that are meant, without surfaces: those have no place of their own.</summary>
    /// <exception cref="LevelEditException">There is nothing else.</exception>
    public static IReadOnlyList<Entity> FindMovable(this IEditContext context, IReadOnlyList<string> references)
    {
        var members = context.FindMembers(references);
        if (members.Any(context.Document.Registry.Has<Dimension>))
        {
            // It is where the things are that it measures.
            members = [.. members.Where(entity => !context.Document.Registry.Has<Dimension>(entity))];
            if (members.Count == 0)
            {
                throw new LevelEditException("not_movable", "A dimension is where the things are that it measures.", "Move those, or say with set_dimension where its line is.");
            }
        }

        var surfaces = members.Where(entity => context.Document.KindOf(entity) == LevelObjectKind.Surface).ToList();
        if (surfaces.Count == 0)
        {
            return members;
        }

        var names = string.Join(", ", surfaces.Select(context.Document.NameOf));
        if (surfaces.Count == members.Count)
        {
            throw new LevelEditException("not_movable", $"{names} is where its grid is, and as high as its value says.", "shape_surface raises and lowers parts of it, and set_grid says which part of the level its grid covers.");
        }

        context.Warn($"{names} stayed, because a surface is where its grid is.");
        return [.. members.Except(surfaces)];
    }

    /// <summary>The middle of the box around all objects, for operations without a pivot.</summary>
    public static Vector3 MiddleOf(this IEditContext context, IEnumerable<Entity> objects)
    {
        LevelBounds? all = null;
        foreach (var entity in objects.Where(entity => !context.Document.IsHelper(entity)))
        {
            all = LevelBounds.Union(all, context.Document.BoundsOf(entity));
        }

        return all?.Center ?? Vector3.Zero;
    }

    public static Solid SolidOf(this IEditContext context, Entity entity)
    {
        return context.Document.KindOf(entity) is LevelObjectKind.Copy or LevelObjectKind.Living or LevelObjectKind.Piece or LevelObjectKind.Repeat ? throw LevelPrefabs.RefuseInside(context.Document, entity)
            : context.Document.TryGetSolid(entity, out var solid) ? solid
            : throw new LevelEditException("not_a_solid", $"{context.Document.NameOf(entity)} is not a solid.",
                "This works on blocks only.");
    }

    /// <summary>Cuts a solid and makes sure that the parts are as closed as the whole was.</summary>
    /// <exception cref="LevelEditException">They are not, which happens when the solid passes through itself.</exception>
    public static SolidSplit SplitChecked(this ISolidSplitter splitter, Solid solid, SolidPlane plane, string? material,
        string name)
    {
        var parts = splitter.Split(solid, plane, material);
        if (solid.Topology.IsClosed && (parts.Front is { Topology.IsClosed: false } || parts.Back is { Topology.IsClosed: false }))
        {
            throw new LevelEditException("cannot_cut", $"{name} cannot be cut cleanly here; its surface passes through itself.",
                "Undo the last changes to its faces, or build it from simpler blocks.");
        }

        parts.Front?.CheckNotInsideOut(solid, name);
        parts.Back?.CheckNotInsideOut(solid, name);
        return parts;
    }

    /// <summary>
    ///     Stores what is left of a solid after a cut. An object whose position was the middle of its shape, which is
    ///     how blocks are created, gets it back there, so position and bounds keep telling the same story.
    /// </summary>
    public static void SetCutShape(this IEditContext context, Entity entity, Solid before, Solid after)
    {
        if (before.Bounds() is { } old && old.Center.Length() < 1e-3f && after.Bounds() is { } bounds
            && bounds.Center.Length() > 1e-5f)
        {
            Double3 middle = bounds.Center;
            var cut = after;
            var pose = context.Document.PoseOf(entity);

            // A texture that is fixed to the object would move along, so shift it back.
            after = after.WithFaces(face => face.Mapping.Space == TextureSpace.Object
                    ? face with { Mapping = face.Mapping with { Offset = OffsetAt(face) } }
                    : face)
                .WithPositions(vertex => ((Double3)vertex.Position - middle).ToVector3());
            context.Set(entity, pose with { Position = pose.ToWorld(middle).ToVector3() });

            Vector2 OffsetAt(SolidFace face)
            {
                var (u, v) = face.Mapping.Project(middle, cut.Normal(face), pose);
                return new Vector2((float)u, (float)v);
            }
        }

        context.Set(entity, new SolidShape(after));
    }

    /// <summary>
    ///     Makes sure that a change has not pushed one side of a solid out through the opposite one. This finds a
    ///     solid that is inside out as a whole, not every place where a surface passes through itself.
    /// </summary>
    /// <returns>The solid.</returns>
    /// <exception cref="LevelEditException">It has.</exception>
    public static Solid CheckNotInsideOut(this Solid after, Solid before, string name)
    {
        return IsInsideOut(after) && !IsInsideOut(before)
            ? throw new LevelEditException("inside_out", $"{name} would be turned inside out: a side would come out through the opposite one.",
                "Use a smaller distance.")
            : after;

        static bool IsInsideOut(Solid solid)
        {
            var volume = solid.SignedVolume();
            return solid.Topology.IsClosed && Math.Abs(volume) > 1e-9 && volume > 0 != (solid.Orientation == SolidOrientation.Outward);
        }
    }

    /// <summary>Deletes the joints that would hold on to nothing when something goes, and says so.</summary>
    /// <param name="gone">All that goes.</param>
    /// <param name="isExpected">Which joints nobody has to be told about.</param>
    public static void DeleteJointsOf(this IEditContext context, IEnumerable<Entity> gone, Func<Entity, Joint, bool>? isExpected = null)
    {
        var document = context.Document;
        var joints = document.Objects().Where(document.Registry.Has<Joint>).ToList();
        if (joints.Count == 0)
        {
            return;
        }

        var ids = gone.Select(document.IdOf).ToHashSet();
        foreach (var entity in joints)
        {
            document.Registry.TryGet<Joint>(entity, out var joint);
            if (!ids.Contains(joint.Part) && !ids.Contains(joint.On))
            {
                continue;
            }

            if (isExpected?.Invoke(entity, joint) != true)
            {
                context.Warn($"The joint {document.NameOf(entity)} was deleted too, because something that it joined is gone.");
            }

            context.Delete(entity);
        }
    }
}
