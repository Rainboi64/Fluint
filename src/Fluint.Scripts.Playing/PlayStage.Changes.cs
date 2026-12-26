//
// PlayStage.Changes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

// What is different from the level, for whoever wants to keep it.
internal sealed partial class PlayStage
{
    // What moves together is placed anew in every step, so after some minutes its parts are not to the last digit where they would be at once.
    private const double SamePlace = 2e-3, SameTurn = 1e-6;

    // A copy whose parts have gone in more directions than this is not worth to look at more closely.
    private const int MostDirections = 16;

    public IReadOnlyList<StageChange> Changes()
    {
        OpenMade();
        Follow(); // What is loose has moved since a script last had something to do.
        var changes = new List<StageChange>();
        foreach (var (entity, number) in _numbers.OrderBy(pair => pair.Value))
        {
            if (_document.Registry.IsAlive(entity) && ChangeOf(entity, number) is { } change)
            {
                changes.Add(change);
                if (change.IsGone && _world.Find(number) != null && _world.IsOpened(number))
                {
                    AddPieces(changes, number, change);
                }
            }
        }

        foreach (var item in _world.Objects)
        {
            if (item is not { MadeBy: not null, In: null } || NewOne(item) is not { } made)
            {
                continue;
            }

            if (made.IsGone)
            {
                AddPieces(changes, item.Number, made with { IsGone = false });
            }
            else
            {
                changes.Add(made);
            }
        }

        return changes;
    }

    private StageChange? ChangeOf(Entity entity, int number)
    {
        var name = _document.NameOf(entity);
        var item = _world.Find(number);
        if (_origins[number] is not { AtRest: var atRest })
        {
            // What is only pointed at, such as a joint, is nowhere by itself. It can have other values.
            if (item is { IsOnlyPointedAt: true } && PartsOf(entity, item.Parts) is { Count: > 0 } parts)
            {
                return new StageChange(name, entity) { Parts = parts };
            }

            // A group is where its objects are, and a ground stays whatever scripts do.
            return item == null && _document.Registry.Has<GroupMarker>(entity) ? new StageChange(name, entity) { IsGone = true } : null;
        }

        var inside = item != null && _world.IsOpened(number) ? Inside(item) : null;
        if (item == null || inside is { IsEmpty: true } or { IsBroken: true })
        {
            return new StageChange(name, entity) { IsGone = true };
        }

        // What is loose or joined is moved by somebody else, who knows better where it is.
        var place = inside?.Place ?? item.Place;
        var isMoved = (!_followed.ContainsKey(entity) || _left.Contains(entity)) && place != atRest.Place;
        var isPainted = item.Material != atRest.Material;
        var isBlock = _document.Registry.Has<SolidShape>(entity);
        var change = new StageChange(name, entity)
        {
            Place = isMoved ? place.ToWorld(atRest.Place.ToLocal(_document.PoseOf(entity))) : null,
            Material = isPainted && isBlock ? item.Material : null,
            Role = item.Class != atRest.Class || !item.Properties.Equals(atRest.Properties) ? new EntityClass(item.Class, item.Properties) : null,
            Factor = FactorOf(item, atRest),
            IsHidden = item.IsHidden != atRest.IsHidden ? item.IsHidden : null,
            Parts = PartsOf(entity, item.Parts),
            IsOtherInside = inside is { IsOther: true } || (isPainted && !isBlock)
        };
        return change.CanKeep || change.IsOtherInside ? change : null;
    }

    private static Vector3? FactorOf(WorldObject item, WorldObject atRest)
    {
        if (item.OwnSize is not { } size)
        {
            return null;
        }

        var factor = new Vector3(By(size.X, atRest.Size.X), By(size.Y, atRest.Size.Y), By(size.Z, atRest.Size.Z));
        return factor == Vector3.One ? null : factor;
    }

    // A script can have set something to what it was anyway.
    private IReadOnlyList<(Type, object?)> PartsOf(Entity entity, ItemParts parts)
    {
        return ReferenceEquals(parts, ItemParts.None) ? [] : [.. parts.All.Where(part => !Equals(part.Value, ComponentTypes.TryGetName(part.Type, out var name) ? _document.Registry.GetComponents(entity).FirstOrDefault(own => own.TypeName == name).Value : null))];
    }

    // What a copy that fell apart consists of now. The parts of it that nobody has let go are among them, because the copy is no longer there to hold them.
    private void AddPieces(List<StageChange> changes, int copy, StageChange whole)
    {
        foreach (var number in _world.LeavesOf(copy))
        {
            var (item, origin) = (_world.Find(number)!, _origins[number]!);
            foreach (var piece in PiecesFor(item, origin).Where(piece => !piece.IsHidden && (!piece.IsPoint || piece.Role != null)))
            {
                changes.Add(new StageChange(origin.Name ?? item.Name, null)
                {
                    Place = item.Place.ToWorld(piece.Pose), Piece = piece with { Pose = Pose.Identity }, Role = piece.Role, By = whole.By, FallsWith = item.FallsWith, Whole = whole, Group = item.Group
                });
            }
        }
    }

    /// <returns>A copy that fell apart is one that is gone.</returns>
    private StageChange? NewOne(WorldObject item)
    {
        var by = _makers.GetValueOrDefault(_world.MakerOf(item.Number), "");
        if (item.Prefab.Length > 0)
        {
            var inside = _world.IsOpened(item.Number) ? Inside(item) : null;
            var own = _known.TryGetValue(item.Prefab, out var content) ? World.ClassOf(content) : null;
            return inside is { IsEmpty: true } ? null : new StageChange(item.Name, null)
            {
                Place = inside?.Place ?? item.Place, Prefab = item.Prefab, Factor = _origins[item.Number] is { AtRest: var atRest } ? FactorOf(item, atRest) : null, By = by, FallsWith = item.FallsWith, IsGone = inside is { IsBroken: true }, IsOtherInside = inside is { IsOther: true } || item.Material.Length > 0,
                Role = item.Class != (own?.ClassName ?? "") || !item.Properties.Equals(own?.Properties ?? PropertyMap.Empty) ? new EntityClass(item.Class, item.Properties) : null
            };
        }

        var piece = PiecesFor(item, null)[0];
        var isPoint = item.Shape.Size.X <= 0;
        return isPoint && item.Class.Length == 0 ? null : new StageChange(item.Name, null)
        {
            Place = item.Place, Piece = isPoint ? piece with { Solid = null } : piece, Role = piece.Role, By = by, FallsWith = item.FallsWith
        };
    }

    /// <summary>Where a copy is, going by its parts: they can have been moved by a script on all of them, while its origin stayed.</summary>
    private Insides Inside(WorldObject copy)
    {
        var parts = new List<(Pose AtRest, WorldObject? Now, WorldObject Before)>();
        Collect(copy.Number, Pose.Identity);

        // Nearly always all of them agree. The place that most of them stand for counts, and of two that of the copy itself.
        var places = new List<(Pose Place, int Count)> { (copy.Place, 0) };
        var (alive, isOther) = (0, false);
        var falls = new HashSet<int?>();
        foreach (var (atRest, now, before) in parts)
        {
            falls.Add(now?.FallsWith);
            if (now == null)
            {
                isOther = true;
                continue;
            }

            alive++;
            isOther |= !LooksLike(now, before with { FallsWith = now.FallsWith });
            var known = places.FindIndex(one => IsAt(one.Place.ToWorld(atRest), now.Place));
            if (known >= 0)
            {
                places[known] = (places[known].Place, places[known].Count + 1);
            }
            else if (places.Count < MostDirections)
            {
                var turn = Quaternion.Normalize(now.Turn * Quaternion.Conjugate(atRest.Rotation));
                places.Add((new Pose(((Double3)now.Place.Position - Pose.Rotate(turn, atRest.Position)).ToVector3(), turn), 1));
            }
        }

        var (place, count) = places.MaxBy(one => one.Count);
        isOther |= count < alive;
        // As one piece it falls as it is. Otherwise its prefab does not say any more how it is, once something loose in it lies elsewhere.
        var isBroken = isOther && (falls.Count > 1 || falls.Contains(null)) && _world.LeavesOf(copy.Number).Exists(_world.HasFallen);
        return new Insides(place, isOther, alive == 0, isBroken);

        void Collect(int whole, Pose at)
        {
            foreach (var number in _world.PartsOf(whole) ?? [])
            {
                var origin = _origins[number]!;
                var atRest = at.ToWorld(origin.InCopy);
                if (_world.IsOpened(number))
                {
                    Collect(number, atRest);
                }
                else
                {
                    parts.Add((atRest, _world.Find(number), origin.AtRest));
                }
            }
        }
    }

    private static bool IsAt(Pose one, Pose other)
    {
        return ((Double3)one.Position - other.Position).Length <= SamePlace && Math.Abs(Quaternion.Dot(one.Rotation, other.Rotation)) >= 1 - SameTurn;
    }

    /// <param name="Place">Where the copy would have to be for most of its parts to be where they are.</param>
    /// <param name="IsOther">Whether something in it is not as the prefab says.</param>
    /// <param name="IsEmpty">Whether nothing is left of it.</param>
    /// <param name="IsBroken">Whether it fell apart.</param>
    private sealed record Insides(Pose Place, bool IsOther, bool IsEmpty, bool IsBroken);
}
