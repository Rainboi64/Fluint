//
// Living.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Operations;

/// <summary>What the operations on living objects share.</summary>
internal static class Living
{
    /// <exception cref="LevelEditException">No loaded module has it.</exception>
    public static IGrowthCalculator Need(this IGrowthCalculator? calculator)
    {
        return calculator ?? throw new LevelEditException("nothing_grows", "Nothing can grow, because the module that lets scripts grow is not loaded.");
    }

    /// <summary>Some settings with others added or replaced. A value that is the default is not kept, so that a new default counts.</summary>
    /// <exception cref="LevelEditException">The script cannot be read, or has no such setting.</exception>
    public static PropertyMap With(this IGrowthCalculator calculator, string path, PropertyMap settings, PropertyMap added)
    {
        var known = calculator.SettingsOf(path);
        foreach (var (name, value) in added)
        {
            if (known[name] is not { } usual)
            {
                throw new LevelEditException("unknown_setting", $"\"{path}\" has no setting \"{name}\".",
                    known.Count == 0 ? "It has no settings at all." : $"It has {string.Join(", ", known.Select(one => $"{one.Key} (normally {one.Value})"))}.");
            }

            settings = value == usual ? settings.Without(name) : settings.With(name, value);
        }

        return settings;
    }

    public static GrownFrom From(IReadOnlyList<Vector3>? outline, float height, bool isLine = false)
    {
        if (outline is { Count: 0 or > GrownFrom.MostPoints } || !float.IsFinite(height) || height < 0 || height > LevelPrefabs.LargestFactor)
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"The outline has {outline?.Count ?? 1} points and the height is {height} m."),
                string.Create(CultureInfo.InvariantCulture, $"Use 1 to {GrownFrom.MostPoints} points and a height of 0 to {LevelPrefabs.LargestFactor} m."));
        }

        return outline == null ? GrownFrom.Point with { Height = height } : new GrownFrom([.. outline], height, isLine);
    }

    /// <summary>The things that somebody named for something to grow on, as they are kept.</summary>
    /// <exception cref="LevelEditException">One of them has no form.</exception>
    public static GrownOn FindOn(this IEditContext context, IReadOnlyList<string> references)
    {
        var document = context.Document;
        return references.Count == 0 ? default : new GrownOn([.. context.FindAll(references).Select(entity =>
        {
            // A piece that was changed by hand comes and goes with the object it is in.
            entity = document.Registry.Has<ByHand>(entity) && document.GroupOf(entity) is { } whole ? whole : entity;
            return document.KindOf(entity) is LevelObjectKind.Layer or LevelObjectKind.Entity or LevelObjectKind.Material or LevelObjectKind.Other
                ? throw new LevelEditException("nothing_to_grow_on", $"{document.NameOf(entity)} has no surface that something could grow on.", "Name a block, a copy, a group or something living.")
                : document.IdOf(entity);
        }).Distinct()]);
    }

    /// <summary>Says what an object grows on from now on.</summary>
    public static void SetOn(this IEditContext context, Entity entity, GrownOn on)
    {
        var registry = context.Document.Registry;
        if (on.Things.Length == 0)
        {
            context.Remove<GrownOn>(entity);
        }
        else
        {
            context.Set(entity, on);
        }

        if (registry.TryGet<GrownOnGone>(entity, out var gone))
        {
            var still = gone.Things.Where(one => on.Things.Contains(one.Id)).ToArray();
            if (still.Length == 0)
            {
                context.Remove<GrownOnGone>(entity);
            }
            else
            {
                context.Set(entity, new GrownOnGone([.. still]));
            }
        }
    }

    /// <summary>
    ///     After objects were copied: a copy grows on the copies of what the original grows on, and on the same as before where there is none.
    ///     A joint joins the copies in the same way, and a dimension measures them.
    /// </summary>
    public static void MapOn(this IEditContext context, Entity copy, IReadOnlyDictionary<StableId, StableId> ids)
    {
        if (context.Document.Registry.TryGet<Joint>(copy, out var joint))
        {
            context.Set(copy, joint with { Part = ids.GetValueOrDefault(joint.Part, joint.Part), On = ids.GetValueOrDefault(joint.On, joint.On) });
        }

        if (context.Document.Registry.TryGet<Dimension>(copy, out var dimension))
        {
            context.Set(copy, dimension with { From = Mapped(dimension.From), To = Mapped(dimension.To) });
        }

        if (context.Document.Registry.TryGet<GrownOn>(copy, out var on) && on.Things.Any(ids.ContainsKey))
        {
            context.Set(copy, new GrownOn([.. on.Things.Select(id => ids.TryGetValue(id, out var other) ? other : id).Distinct()]));
        }

        return;

        DimensionEnd Mapped(in DimensionEnd end)
        {
            return end with { Thing = ids.GetValueOrDefault(end.Thing, end.Thing) };
        }
    }

    /// <summary>
    ///     After objects were copied, and what they are joined to is known: a script that came along means what came along with it. Only where something acts,
    ///     so that a row of pillars stays as small in the file as it was.
    /// </summary>
    public static void KeepTogether(this IEditContext context, IReadOnlyDictionary<StableId, StableId> ids)
    {
        var (document, registry) = (context.Document, context.Document.Registry);
        var copies = ids.Select(pair => (From: pair.Key, Copy: registry.TryGetEntity(pair.Value, out var copy) ? copy : default)).Where(pair => !pair.Copy.IsNull).ToList();
        if (!copies.Exists(pair => registry.Has<ObjectScripts>(pair.Copy) || registry.Has<CopySettings>(pair.Copy) || registry.Has<Joint>(pair.Copy)))
        {
            return;
        }

        var batch = document.IdOf(copies[0].Copy);
        foreach (var (from, copy) in copies)
        {
            context.Set(copy, new CopiedTogether(registry.TryGet<CopiedTogether>(copy, out var before) ? before.Origin : from, batch));
            if (registry.TryGet<ObjectScripts>(copy, out var scripts))
            {
                var mapped = new ObjectScripts([.. scripts.Items.Select(script => script with { Settings = PointedItem.Mapped(script.Settings, ids, NameOf) })]);
                if (!mapped.Equals(scripts))
                {
                    context.Set(copy, mapped);
                }
            }

            if (registry.TryGet<CopySettings>(copy, out var settings) && PointedItem.Mapped(settings.Values, ids, NameOf) is var values && !values.Equals(settings.Values))
            {
                context.Set(copy, new CopySettings(values));
            }
        }

        return;

        string NameOf(StableId id)
        {
            return registry.TryGetEntity(id, out var entity) ? document.NameOf(entity) : "";
        }
    }

    /// <exception cref="LevelEditException">It is not alive.</exception>
    public static Entity FindLiving(this IEditContext context, string reference)
    {
        var entity = context.Find(reference);
        var document = context.Document;
        // Somebody who has chosen a changed piece means the object it is in.
        entity = document.Registry.Has<ByHand>(entity) && document.GroupOf(entity) is { } thing ? thing : entity;
        return document.Registry.Has<Grown>(entity) ? entity
            : throw new LevelEditException("not_living", $"{document.NameOf(entity)} has not grown from a script.", "Use grow to make something that has.");
    }

    /// <summary>The living objects among these. A group stands for those in it, and a changed piece for the object it is in.</summary>
    /// <exception cref="LevelEditException">There is none.</exception>
    public static List<Entity> FindAllLiving(this IEditContext context, IReadOnlyList<string> references)
    {
        var (document, registry) = (context.Document, context.Document.Registry);
        var things = context.FindMembers(references).Select(entity => registry.Has<ByHand>(entity) && document.GroupOf(entity) is { } thing ? thing : entity)
            .Where(registry.Has<Grown>).Distinct().ToList();
        return things.Count > 0 ? things
            : throw new LevelEditException("not_living", $"There is nothing in {string.Join(", ", references)} that has grown from a script.", "Use grow to make something that has.");
    }

    /// <summary>The object that stands for a piece, made when there is none yet.</summary>
    /// <exception cref="LevelEditException">There is no such piece.</exception>
    /// <param name="context">The edit.</param>
    /// <param name="thing">The living object.</param>
    /// <param name="piece">The name of the piece.</param>
    /// <param name="orOnlyParent">The name can also be one that is no piece itself but that pieces are on.</param>
    public static Entity ChangeOf(this IEditContext context, Entity thing, string piece, bool orOnlyParent = false)
    {
        var document = context.Document;
        var id = document.IdOf(thing);
        var name = new PieceName(piece);
        if (document.Growths.ChangeOf(id, name) is { } changed)
        {
            return changed;
        }

        var growth = document.Growths.Of(id);
        if (!growth.TryFind(piece, out _) && !(orOnlyParent && growth.CountOn(name) > 0))
        {
            var close = growth.Pieces.Select(one => one.Name.Path).OrderBy(one => one.Contains(piece, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(one => Math.Abs(one.Length - piece.Length)).Take(5).Select(one => $"\"{one}\"");
            throw new LevelEditException("unknown_piece", $"{document.NameOf(thing)} has no piece \"{piece}\"{(growth.IsGrowing ? " yet, because it is still growing" : "")}.",
                growth.Pieces.Length == 0 ? "It has no pieces at all." : $"For example {string.Join(", ", close)}. level-raycast tells which piece is at a point.");
        }

        var entity = context.Create(context.FreeName(NameOf(document.NameOf(thing), name)), "piece");
        context.Set(entity, new ByHand(name));
        context.Set(entity, new GroupMember(id));
        if (document.Registry.TryGet<OnLayer>(thing, out var layer))
        {
            context.Set(entity, layer);
        }
        else
        {
            context.Remove<OnLayer>(entity);
        }

        return entity;
    }

    /// <summary>tree-1.branch 3.branch 1. The path itself cannot be a part of a name, because a slash there means something inside a copy.</summary>
    public static string NameOf(string thing, PieceName piece)
    {
        var name = $"{thing}.{piece.Path.Replace('/', '.')}";
        // The end says more than the middle, and a number is added when it is not enough.
        return name.Length <= 90 ? name : $"{thing[..Math.Min(thing.Length, 40)]}…{name[^45..]}";
    }

    /// <summary>Gives a changed piece everything that it still got from the script, so that it can be shaped like any other object.</summary>
    /// <returns>False when it is lost or removed and has no form.</returns>
    public static bool Materialise(this IEditContext context, Entity entity)
    {
        var document = context.Document;
        var registry = document.Registry;
        if (!document.Growths.TryGetPiece(entity, out _, out var piece) || document.Growths.StateOf(entity) != ChangeState.Shown)
        {
            return false;
        }

        if (registry.TryGet<PieceMaterial>(entity, out var other))
        {
            piece = piece with { Material = other.Material };
            context.Remove<PieceMaterial>(entity);
        }

        context.Set(entity, document.PoseOf(entity));
        if (!registry.Has<SolidShape>(entity) && !registry.Has<PrefabLink>(entity))
        {
            context.SetForm(entity, piece);
        }

        return true;
    }

    /// <summary>Gives an object another place. When it is a changed piece, those on it that have a place of their own go along; the others do anyway.</summary>
    /// <param name="context">The edit.</param>
    /// <param name="entity">What is moved or turned.</param>
    /// <param name="pose">Where it is then.</param>
    /// <param name="moved">All that this edit moves. They do not go along as well.</param>
    public static void Place(this IEditContext context, Entity entity, Pose pose, IReadOnlyCollection<Entity>? moved = null)
    {
        var old = context.Document.PoseOf(entity);
        context.Set(entity, pose);
        context.TakeAlong(context.Document.Growths.ChangesOn(entity), old, pose, moved);
    }

    /// <summary>Forgets a change by hand. What was moved along with the piece goes back along with it.</summary>
    /// <param name="context">The edit.</param>
    /// <param name="entity">The changed piece.</param>
    /// <param name="deleted">All that this edit deletes.</param>
    public static void BringBack(this IEditContext context, Entity entity, IReadOnlyCollection<Entity>? deleted = null)
    {
        var growths = context.Document.Growths;
        var (old, on) = (context.Document.PoseOf(entity), growths.ChangesOn(entity));
        var isKnown = growths.TryGetPiece(entity, out var thing, out var piece);
        context.Delete(entity);
        if (isKnown)
        {
            context.TakeAlong(on, old, growths.PlaceOf(thing, piece), deleted);
        }
    }

    private static void TakeAlong(this IEditContext context, IReadOnlyList<Entity> pieces, Pose from, Pose to, IReadOnlyCollection<Entity>? except)
    {
        foreach (var piece in pieces)
        {
            if (from != to && except?.Contains(piece) != true && context.Document.Registry.TryGet<Pose>(piece, out var pose))
            {
                context.Set(piece, to.ToWorld(from.ToLocal(pose)));
            }
        }
    }

    /// <summary>What a piece is, as components.</summary>
    public static void SetForm(this IEditContext context, Entity entity, in Piece piece)
    {
        if (piece.Prefab.Length > 0)
        {
            context.Set(entity, new PrefabLink(piece.Prefab).WithFactor(piece.Size));
        }
        else
        {
            context.Set(entity, new SolidShape(Growth.BoxOf(piece)));
        }
    }

    /// <exception cref="LevelEditException">One of them is a piece of a living object, which can only be a part of that.</exception>
    public static void RefusePieces(this IEditContext context, IEnumerable<Entity> objects)
    {
        foreach (var entity in objects)
        {
            if (context.Document.Registry.Has<ByHand>(entity))
            {
                throw LevelPrefabs.RefuseInside(context.Document, entity);
            }
        }
    }
}
