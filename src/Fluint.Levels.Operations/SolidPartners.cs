//
// SolidPartners.cs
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

namespace Fluint.Levels.Operations;

/// <summary>What subtract, join and overlap share: solids of several objects become the shape of one.</summary>
internal static class SolidPartners
{
    /// <summary>The same shape in the same place, relative to another pose. Images stay where they are on its faces.</summary>
    public static Solid SeenFrom(this Solid solid, Pose pose, Pose own)
    {
        var seen = solid.WithPositions(vertex => See(vertex.Position).ToVector3());
        return seen.WithFaces(face =>
        {
            var (normal, newNormal) = (solid.Normal(face), seen.Normal(face));
            return face.Mapping.Space == TextureSpace.World || normal == Double3.Zero || newNormal == Double3.Zero ? face
                : face with { Mapping = face.Mapping.LyingAs(face.Mapping, solid.Position(face.Vertices[0]), normal, own, See, newNormal, pose) };
        });

        Double3 See(Double3 point)
        {
            return pose.ToLocal(own.ToWorld(point));
        }
    }

    /// <summary>The shape of an object that has an inside.</summary>
    /// <exception cref="LevelEditException">It is no solid, or is open somewhere.</exception>
    public static Solid ClosedSolidOf(this IEditContext context, Entity entity)
    {
        var solid = context.SolidOf(entity);
        return solid.Topology.IsClosed ? solid : throw new LevelEditException("not_closed",
            $"{context.Document.NameOf(entity)} is open somewhere, so nobody can say what is inside of it.", "level-describe --problems says where. Close it first, or build it from simpler blocks.");
    }

    /// <summary>Gives an object the first of several shapes, and makes objects like it of the rest.</summary>
    /// <returns>The names of the new ones.</returns>
    public static List<string> SetParts(this IEditContext context, Entity entity, Solid before, IReadOnlyList<Solid> parts)
    {
        var name = context.Document.NameOf(entity);
        var others = new List<string>();
        foreach (var part in parts.Skip(1))
        {
            var other = context.Copy(entity, context.FreeName($"{name}.part-{others.Count + 2}"));
            context.SetCutShape(other, before, part);
            others.Add(context.Document.NameOf(other));
        }

        context.SetCutShape(entity, before, parts[0]);
        return others;
    }

    /// <summary>Deletes objects that have become a part of another one. What was joined to them is joined to that one now.</summary>
    public static void MergeInto(this IEditContext context, Entity entity, IReadOnlyList<Entity> others)
    {
        var document = context.Document;
        var id = document.IdOf(entity);
        var gone = others.Select(document.IdOf).ToHashSet();
        foreach (var joint in document.Objects().Where(document.Registry.Has<Joint>).ToList())
        {
            document.Registry.TryGet<Joint>(joint, out var ends);
            var moved = ends with { Part = gone.Contains(ends.Part) ? id : ends.Part, On = gone.Contains(ends.On) ? id : ends.On };
            if (moved == ends)
            {
                continue;
            }

            if (moved.Part == moved.On)
            {
                context.Warn($"The joint {document.NameOf(joint)} was deleted, because both of its parts are one now.");
                context.Delete(joint);
            }
            else
            {
                context.Set(joint, moved);
            }
        }

        foreach (var other in others)
        {
            context.Delete(other);
        }
    }

    /// <summary>The solids an operation is about, at least two.</summary>
    /// <exception cref="LevelEditException">There are fewer.</exception>
    public static IReadOnlyList<Entity> FindSeveralSolids(this IEditContext context, IReadOnlyList<string> references, string what)
    {
        var solids = context.FindSolids(references);
        return solids.Count > 1 ? solids : throw new LevelEditException("too_few", $"There is only one solid here, {context.Document.NameOf(solids[0])}.", $"Name at least two solids to {what}.");
    }
}
