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
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
    private readonly Dictionary<StableId, Arrangement> _arranged = [];
    private readonly Dictionary<StableId, Growth> _growths = [];
    private readonly Dictionary<StableId, Shown> _shown = [];
    // Things with the same list of pieces look the same, so they get the same object. Forgotten together with the list.
    private readonly ConditionalWeakTable<Piece[], Shown> _whole = [];
    private Dictionary<StableId, Dictionary<string, Entity>> _byHand = [];
    private long _byHandRevision = -1;
    private IReadOnlyCollection<string>? _prefabs;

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

    /// <summary>A seed that nothing with this script has. Not by chance: an operation has to do the same when it is asked again.</summary>
    public int NextSeed(string script)
    {
        var last = 0;
        foreach (var row in _document.Registry.View<Grown>())
        {
            last = row.Item1.Script == script && row.Item1.Seed < int.MaxValue ? Math.Max(last, row.Item1.Seed) : last;
        }

        return last + 1;
    }

    /// <summary>The names of those that are not grown yet.</summary>
    public IReadOnlyList<string> Unfinished => [.. _growths.Where(pair => pair.Value.IsGrowing && _document.Registry.TryGetEntity(pair.Key, out _))
        .Select(pair => _document.Registry.TryGetEntity(pair.Key, out var entity) ? _document.NameOf(entity) : "")];

    /// <summary>The files of the prefabs that pieces are copies of.</summary>
    public IReadOnlyCollection<string> Prefabs => _prefabs ??= [.. _growths.Values.SelectMany(each => each.Files).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>How far a living object is. One that nobody has looked at yet has no pieces.</summary>
    public Growth Of(StableId thing)
    {
        if (!_growths.TryGetValue(thing, out var growth))
        {
            return new Growth();
        }

        // While it grows for the first time, nothing can be missing yet.
        return growth.Recipe == null || ByHand(thing) is not { Count: > 0 } changed ? growth
            : growth with { Lost = [.. changed.Where(pair => IsLost(growth, pair.Value)).Select(pair => pair.Key).Order(StringComparer.Ordinal).Select(name => new PieceName(name))] };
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
        _document.Registry.TryGet<GrownOnGone>(above, out var gone);
        var most = Math.Min(GoneThing.MostPlaces, GrownOnGone.MostPlaces - gone.Things.Where(one => one.Id != id).Sum(one => one.Places.Length));
        if (most <= 0)
        {
            return new GoneThing(id, name, []);
        }

        var asked = _growths.GetValueOrDefault(_document.IdOf(above))?.Asked ?? [];
        // Every second, third ... when there are too many. The first one always, so that there is something.
        var step = Math.Max(1, (asked.Length + most - 1) / most);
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
            _arranged.Remove(thing);
        }
        else
        {
            _growths[thing] = growth with { Lost = [] }; // Worked out when somebody asks.
        }

        if (old?.Pieces != growth?.Pieces || old?.Problem != growth?.Problem || old?.Recipe != growth?.Recipe)
        {
            Version++;
            _prefabs = null;
        }
    }

    /// <summary>What has grown in the level that this one is a copy of. A <see cref="Growth" /> never changes, so both can have the same.</summary>
    internal void TakeOver(LevelGrowths other)
    {
        foreach (var (thing, growth) in other._growths)
        {
            _growths[thing] = growth;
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

    /// <summary>What has become of a changed piece.</summary>
    public ChangeState StateOf(Entity changed)
    {
        if (!_document.Registry.TryGet<ByHand>(changed, out var by) || _document.GroupOf(changed) is not { } thing || !_document.Registry.Has<Grown>(thing)
            || !_growths.TryGetValue(_document.IdOf(thing), out var growth) || IsLost(growth, changed))
        {
            return ChangeState.Lost;
        }

        return ChangesAbove(_document.IdOf(thing), by.Piece).Any(above => IsRemoved(above.Entity)) ? ChangeState.RemovedWithParent
            : by.IsRemoved ? ChangeState.Removed : ChangeState.Shown;
    }

    /// <summary>The changed pieces that are on this changed one, on those too.</summary>
    public IReadOnlyList<Entity> ChangesOn(Entity changed)
    {
        return _document.Registry.TryGet<ByHand>(changed, out var by) && _document.GroupOf(changed) is { } thing && ByHand(_document.IdOf(thing)) is { } all
            ? [.. all.Where(pair => new PieceName(pair.Key).IsOn(by.Piece)).OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value)]
            : [];
    }

    /// <summary>
    ///     Where a piece is in the level when nobody has moved the piece itself. It goes along with the nearest one it is on that was
    ///     changed by hand, or else with the whole.
    /// </summary>
    public Pose PlaceOf(Entity thing, in Piece piece)
    {
        var id = _document.IdOf(thing);
        if (_growths.TryGetValue(id, out var growth))
        {
            foreach (var (name, entity) in ChangesAbove(id, piece.Name))
            {
                if (growth.TryFind(name, out var above))
                {
                    return _document.PoseOf(entity).ToWorld(above.Pose.ToLocal(piece.Pose));
                }
            }
        }

        return _document.PoseOf(thing).ToWorld(piece.Pose);
    }

    /// <summary>
    ///     The pieces that belong to a living object or to a changed piece, without itself and without what belongs to a changed piece
    ///     on it. Relative to that object. Nothing when it is removed.
    /// </summary>
    public IReadOnlyList<Piece> PiecesWith(Entity entity)
    {
        if (_document.Registry.Has<Grown>(entity))
        {
            return !_growths.TryGetValue(_document.IdOf(entity), out var whole) ? [] : Arranged(_document.IdOf(entity), whole) is { } arranged ? arranged.Rest.Pieces : whole.Pieces;
        }

        return StateOf(entity) == ChangeState.Shown ? On(entity)?.Pieces ?? [] : [];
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

        if (!TryGetPiece(entity, out _, out var piece) || StateOf(entity) != ChangeState.Shown)
        {
            return PrefabContent.Nothing;
        }

        var on = On(entity);
        if (registry.TryGet<PrefabLink>(entity, out var link))
        {
            var copy = _document.Prefabs.ContentOf(id, link);
            return on == null ? copy : Together(id, copy, on, () => copy);
        }

        if (registry.TryGet<SolidShape>(entity, out var shape))
        {
            return on == null ? null : Together(id, shape.Solid, on,
                () => new PrefabContent([new LevelPiece(StableId.None, piece.Name.Path, shape.Solid, Pose.Identity, Pose.Identity)], []));
        }

        if (registry.TryGet<PieceMaterial>(entity, out var other))
        {
            piece = piece with { Material = other.Material };
        }

        piece = piece with { Pose = Pose.Identity };
        var contents = _document.Prefabs.Contents;
        if (_shown.GetValueOrDefault(id) is { } shown && shown.Contents == contents && shown.On == on && shown.Single == piece)
        {
            return shown.Content;
        }

        var made = With(Make(new Part([piece], Growth.BoxesOf([piece]))), on);
        _shown[id] = new Shown(contents, made) { Single = piece, On = on };
        return made;
    }

    // What a changed piece is itself, and what is on it.
    private PrefabContent Together(StableId id, object own, Part on, Func<PrefabContent> make)
    {
        var contents = _document.Prefabs.Contents;
        if (_shown.GetValueOrDefault(id) is { } shown && shown.Contents == contents && shown.On == on && ReferenceEquals(shown.Own, own))
        {
            return shown.Content;
        }

        var made = With(make(), on);
        _shown[id] = new Shown(contents, made) { Own = own, On = on };
        return made;
    }

    private PrefabContent With(PrefabContent own, Part? on)
    {
        if (on == null)
        {
            return own;
        }

        var rest = Make(on);
        return new PrefabContent(own.Pieces.AddRange(rest.Pieces), [.. own.Problems.Union(rest.Problems)]);
    }

    // Null when nothing is on it. Of two objects for the same piece only one has it, and when the whole is too large to show, none.
    private Part? On(Entity changed)
    {
        return _document.Registry.TryGet<ByHand>(changed, out var by) && _document.GroupOf(changed) is { } thing && _document.IdOf(thing) is var id
               && ChangeOf(id, by.Piece) == changed && !_document.Prefabs.Excess.ContainsKey(id) && _growths.TryGetValue(id, out var growth)
            ? Arranged(id, growth)?.On.GetValueOrDefault(by.Piece.Path)
            : null;
    }

    private bool IsRemoved(Entity changed)
    {
        return _document.Registry.TryGet<ByHand>(changed, out var by) && by.IsRemoved;
    }

    private bool IsLost(Growth growth, Entity changed)
    {
        // Something can be on a name that is no piece itself, and removing that is a change that counts.
        return _document.Registry.TryGet<ByHand>(changed, out var by) && !growth.Has(by.Piece.Path) && !(by.IsRemoved && growth.CountOn(by.Piece) > 0);
    }

    /// <summary>The changed pieces that this one is on, the nearest first.</summary>
    private IEnumerable<(string Name, Entity Entity)> ChangesAbove(StableId thing, PieceName piece)
    {
        if (ByHand(thing) is not { } changed)
        {
            yield break;
        }

        for (var end = piece.Path.LastIndexOf('/'); end > 0; end = piece.Path.LastIndexOf('/', end - 1))
        {
            var name = piece.Path[..end];
            if (changed.TryGetValue(name, out var entity))
            {
                yield return (name, entity);
            }
        }
    }

    /// <summary>Which pieces go with which changed one. Null when none is changed. As long as nothing about that changes, it is the same object.</summary>
    private Arrangement? Arranged(StableId thing, Growth growth)
    {
        if (ByHand(thing) is not { Count: > 0 } changed)
        {
            return null;
        }

        if (_arranged.TryGetValue(thing, out var known) && known.Of == growth.Pieces && known.Changed.Count == changed.Count
            && changed.All(pair => known.Changed.TryGetValue(pair.Key, out var isRemoved) && isRemoved == IsRemoved(pair.Value)))
        {
            return known;
        }

        var removed = changed.ToDictionary(pair => pair.Key, pair => IsRemoved(pair.Value), StringComparer.Ordinal);
        var names = removed.GetAlternateLookup<ReadOnlySpan<char>>(); // There can be thousands of pieces, each with several steps in its name.
        var boxes = growth.Boxes();
        var rest = new PartBuilder(Pose.Identity);
        var on = new Dictionary<string, PartBuilder>(StringComparer.Ordinal);
        for (var i = 0; i < boxes.Length; i++)
        {
            var piece = growth.Pieces[i];
            var path = piece.Name.Path;
            if (removed.ContainsKey(path))
            {
                continue;
            }

            string? nearest = null;
            var isGone = false;
            for (var end = path.LastIndexOf('/'); end > 0 && !isGone; end = path.LastIndexOf('/', end - 1))
            {
                if (names.TryGetValue(path.AsSpan(0, end), out var name, out isGone) && !isGone && nearest == null && growth.Has(name))
                {
                    nearest = name;
                }
            }

            if (isGone)
            {
                continue;
            }

            if (nearest == null)
            {
                rest.Add(piece, boxes[i]);
                continue;
            }

            if (!on.TryGetValue(nearest, out var part))
            {
                growth.TryFind(nearest, out var parent);
                on.Add(nearest, part = new PartBuilder(parent.Pose));
            }

            part.Add(piece, boxes[i]);
        }

        return _arranged[thing] = new Arrangement(growth.Pieces, removed, rest.Build(), on.ToDictionary(pair => pair.Key, pair => pair.Value.Build(), StringComparer.Ordinal));
    }

    private PrefabContent Whole(StableId id, Entity entity)
    {
        var growth = _growths.GetValueOrDefault(id) ?? new Growth();
        var contents = _document.Prefabs.Contents;
        var arranged = Arranged(id, growth);
        var problem = _document.Prefabs.Excess.GetValueOrDefault(id) ?? growth.Problem;
        var isShown = _document.Prefabs.Excess.Count == 0 || !_document.Prefabs.Excess.ContainsKey(id);
        _document.Registry.TryGet<GrownFrom>(entity, out var from);
        if (_shown.GetValueOrDefault(id) is { } shown && shown.Contents == contents && shown.Pieces == growth.Pieces && shown.Problem == problem && shown.IsShown == isShown
            && shown.From == from && shown.Arranged == arranged)
        {
            return shown.Content;
        }

        var made = isShown && growth.Pieces.Length > 0 ? arranged != null || problem != null
                ? Make(arranged?.Rest ?? new Part(growth.Pieces, growth.Boxes()), problem) : WholeOf(growth)
            : isShown && growth.Recipe != null && problem == null ? PrefabContent.Nothing
            : new PrefabContent([Placeholder(from, problem != null)], problem == null ? [] : [problem]);
        _shown[id] = new Shown(contents, made) { Pieces = growth.Pieces, Problem = problem, IsShown = isShown, From = from, Arranged = arranged };
        return made;
    }

    private PrefabContent WholeOf(Growth growth)
    {
        var contents = _document.Prefabs.Contents;
        var pieces = ImmutableCollectionsMarshal.AsArray(growth.Pieces)!;
        if (_whole.TryGetValue(pieces, out var known) && (growth.Files.Count == 0 || known.Contents == contents))
        {
            return known.Content;
        }

        var made = Make(new Part(growth.Pieces, growth.Boxes()));
        _whole.AddOrUpdate(pieces, new Shown(contents, made));
        return made;
    }

    private PrefabContent Make(Part part, string? problem = null)
    {
        var contents = _document.Prefabs.Contents;
        var (pieces, boxes) = (part.Pieces, part.Boxes);
        var made = ImmutableArray.CreateBuilder<LevelPiece>(pieces.Length);
        var problems = new SortedSet<string>(StringComparer.Ordinal);
        if (problem != null)
        {
            problems.Add(problem);
        }

        for (var i = 0; i < pieces.Length; i++)
        {
            var piece = pieces[i];
            if (boxes[i] is { } box)
            {
                made.Add(new LevelPiece(StableId.None, piece.Name.Path, null, piece.Pose, Pose.Identity) { Box = box });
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
            foreach (var inside in content.InSize(piece.Size).Pieces)
            {
                made.Add(inside.In(piece.Name.Path, piece.Pose));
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
        public Arrangement? Arranged;
        public object? Own;
        public Part? On;
    }

    /// <summary>Some of the pieces, relative to what they belong to, with the shapes of those that are boxes.</summary>
    private sealed record Part(ImmutableArray<Piece> Pieces, PieceBox?[] Boxes);

    private sealed class PartBuilder(Pose around)
    {
        private readonly List<PieceBox?> _boxes = [];
        private readonly ImmutableArray<Piece>.Builder _pieces = ImmutableArray.CreateBuilder<Piece>();

        public void Add(in Piece piece, PieceBox? box)
        {
            _pieces.Add(around == Pose.Identity ? piece : piece with { Pose = around.ToLocal(piece.Pose) });
            _boxes.Add(box);
        }

        public Part Build()
        {
            return new Part(_pieces.ToImmutable(), [.. _boxes]);
        }
    }

    /// <param name="Of">The pieces that this is about.</param>
    /// <param name="Changed">The names that were changed by hand, and whether they are removed.</param>
    /// <param name="Rest">What still belongs to the living object itself.</param>
    /// <param name="On">What goes with a changed piece.</param>
    private sealed record Arrangement(ImmutableArray<Piece> Of, Dictionary<string, bool> Changed, Part Rest, Dictionary<string, Part> On);
}
