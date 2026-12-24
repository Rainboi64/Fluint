//
// LevelGrowths.cs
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
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>
///     What the living objects of a level look like. It is not part of the level: never saved, never undone, never sent to others.
///     <see cref="IGrower" /> fills it; <see cref="LevelDocument.ContentOf" /> and <see cref="LevelDocument.PiecesOf" /> read it, so
///     whoever shows a level needs to know nothing about it.
/// </summary>
/// <remarks>It has only plain data, so that it can stay when the module that grows is replaced.</remarks>
public sealed class LevelGrowths
{
    private readonly LevelDocument _document;
    private readonly Dictionary<StableId, Growth> _growths = [];
    private readonly Dictionary<StableId, Shown> _shown = [];
    private Dictionary<StableId, Dictionary<string, Entity>> _byHand = [];
    private long _byHandRevision = -1;

    internal LevelGrowths(LevelDocument document)
    {
        _document = document;
    }

    /// <summary>Goes up when something has another form.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>Whether anything in the level is alive.</summary>
    public bool HasAny
    {
        get
        {
            foreach (var _ in _document.Registry.View<Grown>())
            {
                return true;
            }

            return false;
        }
    }

    /// <summary>The names of those that are not grown yet.</summary>
    public IReadOnlyList<string> Unfinished => [.. _growths.Where(pair => pair.Value.IsGrowing && _document.Registry.TryGetEntity(pair.Key, out _))
        .Select(pair => _document.Registry.TryGetEntity(pair.Key, out var entity) ? _document.NameOf(entity) : "")];

    /// <summary>The files of the prefabs that pieces are copies of.</summary>
    public IReadOnlyCollection<string> Prefabs
    {
        get;
        private set;
    } = [];

    /// <summary>How far a living object is. One that nobody has looked at yet has no pieces.</summary>
    public Growth Of(StableId thing)
    {
        if (!_growths.TryGetValue(thing, out var growth))
        {
            return new Growth();
        }

        // While it grows for the first time, nothing can be missing yet.
        return growth.Recipe == null || ByHand(thing) is not { Count: > 0 } changed ? growth
            : growth with { Lost = [.. changed.Keys.Where(name => !growth.Has(name)).Order(StringComparer.Ordinal).Select(name => new PieceName(name))] };
    }

    /// <summary>What to tell people about changes by hand whose piece does not grow any more, or null when there are none.</summary>
    public string? LostText(Entity thing)
    {
        const int most = 5;
        var lost = Of(_document.IdOf(thing)).Lost;
        return lost.Count == 0 ? null
            : $"{_document.NameOf(thing)}: {string.Join(", ", lost.Take(most).Select(name => $"\"{name}\""))}{(lost.Count > most ? $" and {lost.Count - most} more" : "")} "
              + (lost.Count == 1 ? "was changed by hand and does not grow any more. The change is kept and comes back when the piece does."
                  : "were changed by hand and do not grow any more. The changes are kept and come back when the pieces do.");
    }

    /// <summary>What to tell people when something that it grew on was deleted, or null.</summary>
    public string? GoneText(Entity thing)
    {
        if (!_document.Registry.TryGet<GrownOn>(thing, out var on))
        {
            return null;
        }

        _document.Registry.TryGet<GrownOnGone>(thing, out var gone);
        var names = on.Things.Where(id => !_document.Registry.TryGetEntity(id, out _))
            .Select(id => gone.Things.FirstOrDefault(one => one.Id == id) is { Name.Length: > 0 } known ? known.Name : "something").ToList();
        return names.Count == 0 ? null
            : $"{_document.NameOf(thing)} grew on {string.Join(" and ", names)}, which was deleted. It keeps its form, and no longer follows anything there.";
    }

    /// <summary>What is kept of a thing for an object that grows on it, when it is deleted now.</summary>
    /// <param name="above">What grows on it.</param>
    /// <param name="id">The thing.</param>
    /// <param name="name">What it is called.</param>
    public GoneThing Keep(Entity above, StableId id, string name)
    {
        _document.Registry.TryGet<GrownOn>(above, out var on);
        var asked = _growths.GetValueOrDefault(_document.IdOf(above))?.Asked ?? [];
        // Every second, third ... when there are too many. The first one always, so that there is something.
        var step = Math.Max(1, (asked.Length + GoneThing.MostPlaces - 1) / GoneThing.MostPlaces);
        // Also what it did not answer. Otherwise it would answer that from now on.
        return new GoneThing(id, name, [.. asked.Where((_, i) => i % step == 0)
            .Select(one => one with { Answer = one.Answer is { } answer && answer.Thing == on.Things.IndexOf(id) ? answer with { Thing = 0 } : null })]);
    }

    /// <summary>For the grower.</summary>
    public void Set(StableId thing, Growth? growth)
    {
        var old = _growths.GetValueOrDefault(thing);
        if (growth == null)
        {
            _growths.Remove(thing);
            _shown.Remove(thing);
        }
        else
        {
            _growths[thing] = growth with { Lost = [] }; // Worked out when somebody asks.
        }

        if (old?.Pieces != growth?.Pieces || old?.Problem != growth?.Problem || old?.Recipe != growth?.Recipe)
        {
            Version++;
            Prefabs = [.. _growths.Values.SelectMany(each => each.Files).Distinct().Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>The living object that an object with <see cref="Levels.ByHand" /> belongs to and the piece it stands for. False when it is lost.</summary>
    public bool TryGetPiece(Entity changed, out Entity thing, out Piece piece)
    {
        piece = default;
        thing = default;
        return _document.Registry.TryGet<ByHand>(changed, out var by) && _document.GroupOf(changed) is { } owner && _document.Registry.Has<Grown>(thing = owner)
               && _growths.TryGetValue(_document.IdOf(owner), out var growth) && growth.TryFind(by.Piece.Path, out piece);
    }

    /// <summary>The object with which somebody changed this piece, or null.</summary>
    public Entity? ChangeOf(StableId thing, PieceName piece)
    {
        return ByHand(thing)?.TryGetValue(piece.Path, out var entity) == true ? entity : null;
    }

    /// <summary>How much there is to draw. See <see cref="PrefabContent.Weight" />.</summary>
    public long WeightOf(StableId thing, IReadOnlyDictionary<string, PrefabContent> prefabs)
    {
        return !_growths.TryGetValue(thing, out var growth) ? 1
            : growth.Files.Count == 0 ? growth.Pieces.Length
            : growth.Pieces.Sum(piece => piece.Prefab.Length > 0 && prefabs.TryGetValue(piece.Prefab, out var content) ? content.Weight : 1);
    }

    /// <summary>What a living object, or the object for a changed piece, consists of. Null when that is its own solid.</summary>
    internal PrefabContent? ContentOf(Entity entity)
    {
        var (id, registry) = (_document.IdOf(entity), _document.Registry);
        if (registry.Has<Grown>(entity))
        {
            return Whole(id, entity);
        }

        if (!TryGetPiece(entity, out _, out var piece) || (registry.TryGet<ByHand>(entity, out var by) && by.IsRemoved))
        {
            return PrefabContent.Nothing;
        }

        if (registry.TryGet<PrefabLink>(entity, out var link))
        {
            return _document.Prefabs.ContentOf(id, link);
        }

        if (registry.Has<SolidShape>(entity))
        {
            return null;
        }

        if (registry.TryGet<PieceMaterial>(entity, out var other))
        {
            piece = piece with { Material = other.Material };
        }

        piece = piece with { Pose = Pose.Identity };
        var contents = _document.Prefabs.Contents;
        if (_shown.GetValueOrDefault(id) is { } shown && shown.Contents == contents && shown.Single == piece)
        {
            return shown.Content;
        }

        var made = Make([piece], null, _ => false);
        _shown[id] = new Shown(contents, made) { Single = piece };
        return made;
    }

    private PrefabContent Whole(StableId id, Entity entity)
    {
        var growth = _growths.GetValueOrDefault(id) ?? new Growth();
        var contents = _document.Prefabs.Contents;
        var changed = ByHand(id);
        var problem = _document.Prefabs.Excess.GetValueOrDefault(id) ?? growth.Problem;
        var isShown = _document.Prefabs.Excess.Count == 0 || !_document.Prefabs.Excess.ContainsKey(id);
        _document.Registry.TryGet<GrownFrom>(entity, out var from);
        if (_shown.GetValueOrDefault(id) is { } shown && shown.Contents == contents && shown.Pieces == growth.Pieces && shown.Problem == problem && shown.IsShown == isShown
            && shown.From == from && SameNames(shown.ByHand, changed))
        {
            return shown.Content;
        }

        var made = isShown && growth.Pieces.Length > 0 ? Make(growth.Pieces, growth, name => changed?.ContainsKey(name) == true, problem)
            : isShown && growth.Recipe != null && problem == null ? PrefabContent.Nothing
            : new PrefabContent([Placeholder(from, problem != null)], problem == null ? [] : [problem]);
        _shown[id] = new Shown(contents, made) { Pieces = growth.Pieces, Problem = problem, IsShown = isShown, From = from, ByHand = changed == null ? [] : [.. changed.Keys] };
        return made;
    }

    private static bool SameNames(HashSet<string> names, Dictionary<string, Entity>? changed)
    {
        return names.Count == (changed?.Count ?? 0) && (changed == null || changed.Keys.All(names.Contains));
    }

    private PrefabContent Make(ImmutableArray<Piece> pieces, Growth? growth, Func<string, bool> isLeftOut, string? problem = null)
    {
        var contents = _document.Prefabs.Contents;
        var boxes = growth?.Boxes() ?? Growth.BoxesOf(pieces);
        var made = ImmutableArray.CreateBuilder<LevelPiece>(pieces.Length);
        var problems = new SortedSet<string>(StringComparer.Ordinal);
        if (problem != null)
        {
            problems.Add(problem);
        }

        for (var i = 0; i < pieces.Length; i++)
        {
            var piece = pieces[i];
            if (isLeftOut(piece.Name.Path))
            {
                continue;
            }

            if (boxes[i] is { } box)
            {
                made.Add(new LevelPiece(StableId.None, piece.Name.Path, box, piece.Pose, Pose.Identity));
                continue;
            }

            var content = contents.GetValueOrDefault(piece.Prefab);
            var wrong = content == null ? $"\"{piece.Prefab}\" has not been read."
                : content.HasLiving ? $"\"{piece.Prefab}\" has something living in it, so it cannot be a piece of a living object."
                : !LevelPrefabs.IsUsable(piece.Size) ? FormattableString.Invariant($"A copy of \"{piece.Prefab}\" has the size [{piece.Size.X}, {piece.Size.Y}, {piece.Size.Z}], which cannot be shown.")
                : null;
            if (wrong != null)
            {
                problems.Add(wrong);
                made.Add(Placeholder(GrownFrom.Point, true) with { Name = $"{piece.Name}/placeholder", Pose = piece.Pose });
                continue;
            }

            problems.UnionWith(content!.Problems);
            foreach (var part in content.InSize(piece.Size).Pieces)
            {
                made.Add(part.In(piece.Name.Path, piece.Pose));
            }
        }

        return new PrefabContent(made.ToImmutable(), [.. problems]);
    }

    private Dictionary<string, Entity>? ByHand(StableId thing)
    {
        if (_byHandRevision != _document.Revision)
        {
            _byHand = [];
            foreach (var row in _document.Registry.View<ByHand>())
            {
                if (!_document.Registry.TryGet<GroupMember>(row.Entity, out var member))
                {
                    continue;
                }

                if (!_byHand.TryGetValue(member.Group, out var pieces))
                {
                    _byHand.Add(member.Group, pieces = new Dictionary<string, Entity>(StringComparer.Ordinal));
                }

                // Two users can change the same piece at the same moment.
                var name = row.Item1.Piece.Path;
                if (!pieces.TryGetValue(name, out var other) || _document.IdOf(other).CompareTo(_document.IdOf(row.Entity)) < 0)
                {
                    pieces[name] = row.Entity;
                }
            }

            _byHandRevision = _document.Revision;
        }

        return _byHand.GetValueOrDefault(thing);
    }

    // Where it will grow: the ground it covers, or a cube of a metre.
    private static LevelPiece Placeholder(GrownFrom from, bool isProblem)
    {
        var box = from.Points.Length > 1 ? from.Bounds : new LevelBounds(new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 1, 0.5f));
        box = new LevelBounds(box.Min, Vector3.Max(box.Max, box.Min + new Vector3(0.1f, 0.1f, 0.1f)));
        return new LevelPiece(StableId.None, "placeholder", PrefabContent.Box(box, isProblem ? PrefabContent.PlaceholderMaterial : ""), Pose.Identity, Pose.Identity) { IsPlaceholder = true };
    }

    /// <summary>A content and all it was made of. As long as that is the same, everybody gets the same object and sees that nothing changed.</summary>
    private sealed record Shown(IReadOnlyDictionary<string, PrefabContent> Contents, PrefabContent Content)
    {
        public ImmutableArray<Piece> Pieces;
        public Piece? Single;
        public string? Problem;
        public bool IsShown;
        public GrownFrom From;
        public HashSet<string> ByHand = [];
    }
}
